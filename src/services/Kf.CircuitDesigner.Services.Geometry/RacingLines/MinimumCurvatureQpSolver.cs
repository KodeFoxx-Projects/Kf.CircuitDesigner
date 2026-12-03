using Kf.CircuitDesigner.Core.Shared.Math;

namespace Kf.CircuitDesigner.Services.Geometry.RacingLines;

public sealed record PathGeometry(
    Vec2[] Positions,
    double[] SegmentLengths,
    Vec2[] Tangents,
    Vec2[] LeftNormals,
    double[] Headings,
    double[] Curvatures,
    double TotalPathLength,
    double IntegratedCurvatureSquared);

/// <summary>
/// Stage 1: Closed periodic C² Minimum-Curvature Quadratic Program (Heilmeier / TUM FTM formulation)
/// solved natively in C# via ADMM with exact O(N) cyclic pentadiagonal factorization and SQP relinearization.
/// </summary>
public static class MinimumCurvatureQpSolver
{
    private const int SqpOuterIterations = 3;
    private const int AdmmIterations = 120;

    public static (double[] Alpha, PathGeometry Geometry, bool Converged, double PeakResidual) Solve(TrackCorridor corridor)
    {
        var n = corridor.Count;
        var alpha = new double[n];

        // Start safely inside corridor bounds (in case a narrow section has asymmetric bounds).
        for (var i = 0; i < n; i++)
            alpha[i] = Math.Clamp(0.0, corridor.AlphaMin[i], corridor.AlphaMax[i]);

        var bestAlpha = (double[])alpha.Clone();
        var bestGeom = EvaluatePath(corridor, bestAlpha);
        var converged = true;
        var finalResidual = 0.0;

        for (var sqp = 0; sqp < SqpOuterIterations; sqp++)
        {
            var geom = EvaluatePath(corridor, alpha);
            var (candidate, residual) = SolveLinearizedQp(corridor, geom, alpha);
            finalResidual = residual;

            var candGeom = EvaluatePath(corridor, candidate);
            if (candGeom.IntegratedCurvatureSquared <= bestGeom.IntegratedCurvatureSquared * 1.0005 || sqp == 0)
            {
                alpha = candidate;
                if (candGeom.IntegratedCurvatureSquared < bestGeom.IntegratedCurvatureSquared)
                {
                    bestAlpha = (double[])candidate.Clone();
                    bestGeom = candGeom;
                }
            }
            else
            {
                // Damped SQP fallback step if relinearization overshot on an extreme hairpin
                var damped = new double[n];
                for (var i = 0; i < n; i++)
                    damped[i] = Math.Clamp(0.5 * (alpha[i] + candidate[i]), corridor.AlphaMin[i], corridor.AlphaMax[i]);

                var dampedGeom = EvaluatePath(corridor, damped);
                if (dampedGeom.IntegratedCurvatureSquared < bestGeom.IntegratedCurvatureSquared)
                {
                    alpha = damped;
                    bestAlpha = (double[])damped.Clone();
                    bestGeom = dampedGeom;
                }
                else
                {
                    break;
                }
            }

            if (residual > 0.25)
                converged = false;
        }

        return (bestAlpha, bestGeom, converged, finalResidual);
    }

    private static (double[] Alpha, double MaxResidual) SolveLinearizedQp(
        TrackCorridor corridor,
        PathGeometry refGeom,
        double[] warmStart)
    {
        var n = corridor.Count;
        var kPrev = new double[n];
        var kCurr = new double[n];
        var kNext = new double[n];
        var b = new double[n];
        var w = new double[n];

        // Build periodic tridiagonal Euclidean curvature linearization around current iterate refGeom:
        //   kappa_i(alpha) ≈ n_ref[i] · D2(c + alpha * n_c)[i]
        //                  = b[i] + kPrev[i]*alpha[i-1] + kCurr[i]*alpha[i] + kNext[i]*alpha[i+1]
        for (var i = 0; i < n; i++)
        {
            var prev = (i - 1 + n) % n;
            var next = (i + 1) % n;

            var hPrev = Math.Max(0.25, refGeom.SegmentLengths[prev]);
            var hNext = Math.Max(0.25, refGeom.SegmentLengths[i]);
            var hAvg = 0.5 * (hPrev + hNext);

            var cPrev = 1.0 / (hPrev * hAvg);
            var cNext = 1.0 / (hNext * hAvg);
            var cCurr = -(cPrev + cNext);

            var nRef = refGeom.LeftNormals[i];

            var c2 = corridor.Center[prev] * cPrev
                   + corridor.Center[i] * cCurr
                   + corridor.Center[next] * cNext;

            b[i] = Vec2.Dot(nRef, c2);
            kPrev[i] = cPrev * Vec2.Dot(nRef, corridor.LeftNormal[prev]);
            kCurr[i] = cCurr * Vec2.Dot(nRef, corridor.LeftNormal[i]);
            kNext[i] = cNext * Vec2.Dot(nRef, corridor.LeftNormal[next]);
            w[i] = hAvg;
        }

        // Assemble symmetric cyclic pentadiagonal Hessian H = K^T W K + lambda1 * D1^T D1 + lambda0 * I
        // and linear term f = K^T W b.
        var d0 = new double[n];
        var d1 = new double[n];
        var d2 = new double[n];
        var f = new double[n];

        for (var i = 0; i < n; i++)
        {
            var prev = (i - 1 + n) % n;
            var next = (i + 1) % n;
            var wi = w[i];

            var kp = kPrev[i];
            var kc = kCurr[i];
            var kn = kNext[i];
            var bi = b[i];

            // Diagonal contributions from row i of K: (prev, prev), (i, i), (next, next)
            d0[prev] += wi * kp * kp;
            d0[i] += wi * kc * kc;
            d0[next] += wi * kn * kn;

            // Off-diagonal +1 contributions: (prev, i) -> d1[prev], (i, next) -> d1[i]
            d1[prev] += wi * kp * kc;
            d1[i] += wi * kc * kn;

            // Off-diagonal +2 contribution: (prev, next) -> d2[prev]
            d2[prev] += wi * kp * kn;

            // Linear term f = K^T W b
            f[prev] += wi * kp * bi;
            f[i] += wi * kc * bi;
            f[next] += wi * kn * bi;
        }

        // Light physical smoothness & straightaway uniqueness regularization
        // (keeps straightaways calm and prevents floating without ever blunting corners)
        const double lambdaSlope = 2.5e-5;
        const double lambdaTikhonov = 1.5e-7;
        for (var i = 0; i < n; i++)
        {
            var hNext = Math.Max(0.25, refGeom.SegmentLengths[i]);
            var next = (i + 1) % n;
            var sW = lambdaSlope / hNext;
            d0[i] += sW + lambdaTikhonov;
            d0[next] += sW;
            d1[i] -= sW;
        }

        // Choose well-conditioned ADMM penalty rho from median diagonal of H
        var diagCopy = (double[])d0.Clone();
        Array.Sort(diagCopy);
        var medianDiag = Math.Max(1e-6, diagCopy[n / 2]);
        var rho = Math.Clamp(medianDiag * 0.35, 1e-5, 5.0);

        var a0 = new double[n];
        for (var i = 0; i < n; i++)
            a0[i] = d0[i] + rho;

        var linearSolver = CyclicPentadiagonalSolver.Factor(a0, d1, d2);

        // ADMM for: min 0.5 * x^T H x + f^T x   s.t.  z in [AlphaMin, AlphaMax], x = z
        var x = new double[n];
        var z = new double[n];
        var u = new double[n];
        var rhs = new double[n];

        for (var i = 0; i < n; i++)
            z[i] = Math.Clamp(warmStart[i], corridor.AlphaMin[i], corridor.AlphaMax[i]);

        var maxResidual = 0.0;
        const double relax = 1.55; // over-relaxation speeds ADMM convergence ~1.7x

        for (var iter = 0; iter < AdmmIterations; iter++)
        {
            for (var i = 0; i < n; i++)
                rhs[i] = -f[i] + rho * (z[i] - u[i]);

            linearSolver.Solve(rhs, x);

            maxResidual = 0.0;
            for (var i = 0; i < n; i++)
            {
                var xHat = relax * x[i] + (1.0 - relax) * z[i];
                var zNew = Math.Clamp(xHat + u[i], corridor.AlphaMin[i], corridor.AlphaMax[i]);
                var rPrimal = Math.Abs(x[i] - zNew);
                if (rPrimal > maxResidual) maxResidual = rPrimal;

                u[i] += xHat - zNew;
                z[i] = zNew;
            }

            if (iter > 25 && maxResidual < 5e-4)
                break;
        }

        return (z, maxResidual);
    }

    /// <summary>
    /// Computes exact closed-loop Euclidean positions, arc-length spacings, tangents, normals,
    /// and signed curvatures for any lateral offset profile alpha[0..N-1].
    /// </summary>
    public static PathGeometry EvaluatePath(TrackCorridor corridor, double[] alpha)
    {
        var n = corridor.Count;
        var pos = new Vec2[n];
        for (var i = 0; i < n; i++)
            pos[i] = corridor.Center[i] + corridor.LeftNormal[i] * alpha[i];

        var segLen = new double[n];
        var totalLen = 0.0;
        for (var i = 0; i < n; i++)
        {
            var next = (i + 1) % n;
            var len = Math.Max(0.05, Vec2.Distance(pos[i], pos[next]));
            segLen[i] = len;
            totalLen += len;
        }

        var tangents = new Vec2[n];
        var normals = new Vec2[n];
        var headings = new double[n];
        var curvatures = new double[n];
        var intK2 = 0.0;

        for (var i = 0; i < n; i++)
        {
            var prev = (i - 1 + n) % n;
            var next = (i + 1) % n;

            var hPrev = segLen[prev];
            var hNext = segLen[i];
            var hSum = hPrev + hNext;

            // Exact quadratic Lagrange 1st & 2nd derivatives w.r.t. chord arc-length
            var vPrev = (pos[i] - pos[prev]) / hPrev;
            var vNext = (pos[next] - pos[i]) / hNext;

            var d1 = (vPrev * hNext + vNext * hPrev) / hSum;
            var speed = d1.Length;
            var tan = speed > 1e-9 ? d1 / speed : corridor.Tangent[i];
            var nrm = tan.LeftNormal();

            var d2 = (vNext - vPrev) * (2.0 / hSum);
            var kappa = speed > 1e-6 ? Vec2.Cross(d1, d2) / (speed * speed * speed) : 0.0;
            // Guard against numerical spikes if two points nearly coincide
            kappa = Math.Clamp(kappa, -0.35, 0.35);

            tangents[i] = tan;
            normals[i] = nrm;
            headings[i] = Math.Atan2(tan.Y, tan.X);
            curvatures[i] = kappa;
            intK2 += kappa * kappa * (0.5 * hSum);
        }

        return new PathGeometry(pos, segLen, tangents, normals, headings, curvatures, totalLen, intK2);
    }
}
