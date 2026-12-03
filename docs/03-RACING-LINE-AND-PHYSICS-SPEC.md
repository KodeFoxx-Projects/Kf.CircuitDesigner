# Racing Line Solver & Vehicle Physics Specification

This specification solves the core problem that broke `Kf.TrackLab`: calculating **how real racecars follow a designed circuit**—taking smooth, physically optimal racing lines and actually driving them through tyre forces rather than heuristics or teleports.

The math draws on published motorsport trajectory-optimization literature (e.g., Heilmeier et al. / TUM FTM minimum-curvature and velocity-profile papers; Betz et al. autonomous racing survey) implemented **natively in clean C#** with zero external LGPL code.

---

## 1. Three Strictly Separate Representations

Every circuit simulation distinguishes three immutable, versioned objects:

1. **`CompiledTrack`** — The physical road: uniform arc-length samples $s_i \in [0, L)$ ($\Delta s \approx 1.0\text{–}2.0\text{ m}$), centreline $(x_i, y_i)$, tangent $\psi_i$, curvature $\kappa_i$, left/right road half-widths $(w_{L,i}, w_{R,i})$, compiled kerbs/runoff surfaces, and signed world-space banking $\beta_i$.
2. **`PlannedTrajectory`** — The racing line computed for a specific `(CompiledTrack, VehicleProfile, SurfaceConditions, DriverStrategy)`: arrays of `(s, d, x, y, heading, curvature, targetSpeedMps, targetAxMps2, targetAyMps2, brakePointFlags)` plus solver diagnostics and predicted lap time.
3. **`RecordedLap`** — What the simulated car *actually* drove under dynamic tyre physics and its path-following controller. Comparing `PlannedTrajectory` vs. `RecordedLap` reveals where a circuit's corners, kerbs, or banking challenge the car.

---

## 2. Stage 1 — Periodic Minimum-Curvature Quadratic Program (QP)

### Geometry Formulation
Let the closed track be discretized into $N$ periodic stations ($N \approx 250\text{–}800$ depending on track length, $\Delta s \approx 2\text{–}3\text{ m}$ for solver nodes, upsampled smoothly via periodic cubic spline afterward).

At each station $i \in \{0, \dots, N-1\}$, the racing line point is parameterized by a single scalar lateral offset $\alpha_i$ along the centreline left normal $\mathbf{n}_i$:

$$\mathbf{p}_i(\alpha_i) = \mathbf{c}_i + \alpha_i \mathbf{n}_i$$

Subject to exact **vehicle-footprint corridor bounds**:

$$-\big(w_{R,i} - \tfrac{b_{\text{car}}}{2} - m_{\text{safe}} + k_{R,i}\big) \;\le\; \alpha_i \;\le\; \big(w_{L,i} - \tfrac{b_{\text{car}}}{2} - m_{\text{safe}} + k_{L,i}\big)$$

where $b_{\text{car}}$ is the car body width, $m_{\text{safe}}$ is edge margin (strategy-dependent), and $k_{L,i}, k_{R,i} \ge 0$ is the legal kerb-clip allowance where an authored kerb strip exists (zero where grass/gravel/barrier borders the asphalt).

### Curvature Approximation & Quadratic Objective
For a periodic cubic spline through $\mathbf{p}_i(\alpha_i)$, the second derivatives $\mathbf{p}''_i$ are a **linear function** of the offset vector $\boldsymbol{\alpha} \in \mathbb{R}^N$:

$$x''(\boldsymbol{\alpha}) = A_x \boldsymbol{\alpha} + b_x, \qquad y''(\boldsymbol{\alpha}) = A_y \boldsymbol{\alpha} + b_y$$

Using the standard small-angle linearization of squared curvature (exact at small heading deviation from the centreline, then iterated 2–3 times by relinearizing around the updated reference line—Sequential Quadratic Programming, SQP):

$$\kappa_i(\boldsymbol{\alpha}) \approx \frac{x'_i y''_i(\boldsymbol{\alpha}) - y'_i x''_i(\boldsymbol{\alpha})}{\big({x'_i}^2 + {y'_i}^2\big)^{3/2}}$$

Minimizing integrated squared curvature across the entire closed loop becomes a strictly convex **sparse Quadratic Program**:

$$\min_{\boldsymbol{\alpha}} \; \frac{1}{2} \boldsymbol{\alpha}^T H \boldsymbol{\alpha} + \mathbf{f}^T \boldsymbol{\alpha} \quad \text{subject to} \quad \boldsymbol{\alpha}_{\min} \le \boldsymbol{\alpha} \le \boldsymbol{\alpha}_{\max}$$

### Why This Completely Solves TrackLab's Racing-Line Bugs
- **Global coupling across corner complexes**: Chicanes, S-bends, and double-apex corners are solved simultaneously in one linear system—never stitched from isolated corner templates.
- **Guaranteed `C²` periodic smoothness**: Wrap-around boundary conditions at $s = 0 / L$ are built directly into the spline matrix. Lateral "cliffs" cannot occur, so no cliff-killer or smoothing band-aids are needed.
- **Native C# solver**: Because the spline operator is sparse and $H$ is symmetric positive definite (with tiny Tikhonov regularization $\epsilon I$ on straightaways so straight lines stay clean and unique), we solve the box-constrained QP directly in C# via **ADMM** (Alternating Direction Method of Multipliers with a pre-factored cyclic pentadiagonal/banded Cholesky or sparse LDLᵀ factorization) or **L-BFGS-B**. For $N = 400$, one SQP pass takes only a few milliseconds in C#—fast enough for live interactive feedback while editing!

---

## 3. Stage 2 — Combined-Grip Friction-Ellipse Velocity Profile

Given any smooth candidate path $(s_i, \kappa_i)$ and local surface/banking properties $(\mu_i, \beta_i)$, compute the physically feasible speed profile $v_i$:

### Step A — Steady-State Cornering Speed Limit $v_{\text{lim}, i}$
At each station, normal load per unit mass combines gravity on the banked surface plus aerodynamic downforce:

$$g_{\text{norm}, i}(v) = g_0 \cos\beta_i + \frac{\tfrac{1}{2} \rho C_L A \, v^2}{m}$$

Signed lateral gravity along the car's left axis (accounting for world-space crossfall and driving direction):

$$g_{\text{lat}, i} = -g_0 \sin\beta_i \quad (\text{signed in active driving-left frame})$$

For a corner of signed curvature $\kappa_i$, required lateral acceleration is $a_y = \kappa_i v^2$. The tyre must supply $a_{y,\text{tyre}} = \kappa_i v^2 - g_{\text{lat},i}$, bounded by $\mu_i g_{\text{norm},i}(v)$. Solving this quadratic in $v^2$ yields the exact closed-form banking-and-downforce corner speed limit (clamped to the car's drag/power top speed $v_{\text{top}}$).

### Step B — Forward Acceleration Sweep (Traction + Aero Drag + Combined Grip)
Starting from the minimum-speed point on the loop (two full laps for periodic closure), advance from $i$ to $i+1$:
1. Compute lateral tyre demand at $v_i$: $a_{y,\text{tyre}} = \kappa_i v_i^2 - g_{\text{lat},i}$, and lateral tyre capacity $a_{y,\max} = \mu_i g_{\text{norm},i}(v_i)$.
2. Remaining longitudinal traction fraction from the **friction ellipse**:
   $$u_{\text{long}} = \sqrt{\max\!\left(0,\; 1 - \left(\frac{a_{y,\text{tyre}}}{a_{y,\max}}\right)^2\right)}$$
3. Available longitudinal acceleration is limited by **both** driven-axle tyre traction (including RWD/AWD/FWD traction fraction) and engine power/torque curve minus aerodynamic drag and rolling resistance:
   $$a_{x,\text{avail}} = \min\!\big(a_{x,\text{tyre,drive}} \cdot u_{\text{long}},\; \tfrac{F_{\text{engine}}(v_i)}{m}\big) - \frac{\tfrac{1}{2}\rho C_D A \, v_i^2}{m} - c_{rr} g_{\text{norm},i}$$
4. Integrate $v_{i+1} = \min\!\big(v_{\text{lim},i+1},\; \sqrt{v_i^2 + 2 a_{x,\text{avail}} \Delta s_i}\big)$.

### Step C — Backward Braking Sweep (Trail-Braking Friction Ellipse)
Sweeping backward around the closed loop (two passes):
1. Compute remaining braking capacity under combined lateral load:
   $$a_{x,\text{brake}} = \min\!\big(a_{x,\text{tyre,brake}} \cdot u_{\text{long}},\; \tfrac{F_{\text{brake,max}}}{m}\big) + \frac{\tfrac{1}{2}\rho C_D A \, v_{i+1}^2}{m} + c_{rr} g_{\text{norm},i+1}$$
2. Integrate $v_i = \min\!\big(v_i,\; \sqrt{v_{i+1}^2 + 2 a_{x,\text{brake}} \Delta s_i}\big)$.

Result: authentic **trail-braking** curves (high deceleration in the straight braking zone, smoothly tapering brake force as lateral g builds toward the apex) and authentic **corner-exit traction limits** (high-power cars like GT/Open-Wheel must unwind steering before full throttle).

---

## 4. Stage 3 — Minimum-Time Refinement (Discovering Real Late Apexes)

A pure minimum-curvature line maximizes apex speed, which is close to optimal for low-power cars (e.g., Karts), **but** for high-power racecars (GT3, Open-Wheel) entering a corner before a long straight, sacrificing entry speed for a **later apex** straightens the exit earlier and cuts integrated lap time $T = \sum \frac{2 \Delta s_i}{v_i + v_{i+1}}$.

Starting from the smooth minimum-curvature QP solution $\boldsymbol{\alpha}^{(0)}$:
- Parameterize smooth perturbations using a low-frequency periodic spline / corner-localized smooth basis (preserving `C²` smoothness and corridor box constraints).
- Evaluate exact Stage 2 lap time $T(\boldsymbol{\alpha})$ via finite-difference / Powell / L-BFGS-B updates on the smooth lateral basis (with curvature smoothness penalty to prevent jaggedness).
- Accept updates **strictly when predicted lap time improves** and corridor/smoothness invariants hold.
- Expose both lines in Hotlap Lab so the user can visually compare **Centreline vs. Minimum-Curvature vs. Time-Optimal** and see *why* the GT/Open-Wheel car takes a later apex than the Kart on the same hairpin!

---

## 5. Force-Coupled Vehicle Physics (3-DOF Dynamic Bicycle + Weight Transfer)

Simulated at fixed **`dt = 1/120 s`** using **semi-implicit RK2 (midpoint) integration** so high-stiffness tyres stay numerically stable at both low and high speeds:

### State Vector
- World pose: $(X, Y, \psi)$
- Body-frame velocities & yaw rate: $(v_x, v_y, r)$
- Actuator states (first-order rate-limited): steering angle $\delta$, throttle $\tau$, brake $\beta_{\text{brk}}$
- Powertrain state: `gear` ($1 \dots G$), `engineRpm` (computed from driven wheel speed + clutch/idle floor + shift cut)

### Normal Loads & Longitudinal Load Transfer
- Total normal load: $F_z = m g_0 \cos\beta_{\text{bank}} + \tfrac{1}{2}\rho C_L A v_x^2$
- Static split: $F_{z,f0} = F_z \frac{l_r}{L}$, $F_{z,r0} = F_z \frac{l_f}{L}$
- Longitudinal transfer from previous-step longitudinal acceleration $a_x$:
  $$\Delta F_z = \frac{m \, h_{\text{cg}} \, a_x}{L}, \qquad F_{z,f} = F_{z,f0} - \Delta F_z, \qquad F_{z,r} = F_{z,r0} + \Delta F_z$$
  *(Braking shifts weight onto the front tyres for turn-in; acceleration shifts weight onto the rear tyres for traction!)*

### Smooth Saturating Tyre Model (Simplified Pacejka / Fiala Brush)
For front and rear axles ($k \in \{f, r\}$):
- Regularized slip angles (smooth transition below $v_x < 2\text{ m/s}$ to prevent `atan2` chatter at standstill):
  $$\alpha_f = \delta - \arctan\!\left(\frac{v_y + l_f r}{v_{x,\text{reg}}}\right), \qquad \alpha_r = -\arctan\!\left(\frac{v_y - l_r r}{v_{x,\text{reg}}}\right)$$
- Smooth Pacejka-style lateral force curve (peak at $\alpha_{\text{peak}}$, gentle post-peak falloff so oversteer/understeer feels natural and recoverable):
  $$F_{y,k}^{\text{pure}} = \mu_k F_{z,k} \sin\!\Big(C_k \arctan\!\big(B_k \alpha_k - E_k (B_k \alpha_k - \arctan(B_k \alpha_k))\big)\Big)$$
- Combined-slip friction ellipse per axle scales $(F_{x,k}, F_{y,k})$ smoothly inside $(\mu_k F_{z,k})$ so heavy braking genuinely limits front turn-in and heavy throttle genuinely causes rear-axle power oversteer.

### Four-Wheel Surface Footprint Sampling
Each of the 4 wheel positions (`FL`, `FR`, `RL`, `RR`) in world coordinates is queried against `CompiledTrack` surfaces (`Asphalt`, `Kerb`, `Concrete`, `Gravel`, `Grass`).
- Front axle $\mu_f$ and rolling resistance average `FL` and `FR`; rear axle averages `RL` and `RR`.
- Dipping two wheels onto grass or gravel immediately reduces axle grip and pulls the car via asymmetric drag/rolling resistance; clipping a kerb gives realistic kerb feedback and optional mild grip/bump modulation.

### Honest Body Acceleration Reporting
Reported telemetry accelerations include centripetal terms (fixing TrackLab's omission):
$$a_{x,\text{meas}} = \dot{v}_x - r v_y, \qquad a_{y,\text{meas}} = \dot{v}_y + r v_x, \qquad g_{\text{lat}} = \frac{a_{y,\text{meas}}}{9.80665}, \qquad g_{\text{long}} = \frac{a_{x,\text{meas}}}{9.80665}$$

---

## 6. Path-Following Driver Controller

The AI driver in Hotlap Lab drives the **exact same actuator interface** (`steer`, `throttle`, `brake`) as a human would—never nudging position or overriding yaw:

- **Lateral control**: Curvature feedforward $\delta_{\text{ff}} = \arctan(L \kappa_{\text{plan}})$ + understeer-gradient compensation + Stanley/lookahead cross-track & heading-error feedback.
- **Longitudinal control**: Tracks `PlannedTrajectory.TargetSpeedMps` with brake-point lookahead tied to actual deceleration budget, plus slip-angle modulation (eases throttle smoothly if rear slip exceeds threshold; eases brake if front tyres saturate).
- **Driver strategy presets**:
  - `Safe` (0.86 utilisation margin, wider edge buffer, earlier braking)
  - `Balanced` (0.94 utilisation margin)
  - `Push` (0.985 utilisation margin, full kerb usage)
  - `Limit` (1.00 utilisation margin, aggressive slip threshold—fast when clean, genuinely risks running wide or oversteering!)

---

## 7. Built-In Quantitative Verification Fixtures (xUnit)

Before any UI polish is declared complete, automated deterministic xUnit tests must prove:
1. **Banked Oval (CW & CCW)**: Periodic seam continuity ($\Delta\kappa$ at $s=0$ continuous), positive vs. negative banking produces distinct attainable corner speeds, and reversing direction preserves physical world-space terrain.
2. **Hairpin → Long Straight**: Time-optimal racing line discovers a later apex and beats both centreline and pure minimum-curvature predicted lap time for GT / Open-Wheel profiles.
3. **S-Chicane & Double-Apex**: Single smooth trajectory across the entire complex with zero lateral cliffs and strictly lower peak curvature than centreline.
4. **Narrow Kart Circuit**: Entire car footprint stays strictly inside legal asphalt + kerb corridor at every station.
5. **Physics Laws**:
   - Combined-grip circle holds under simultaneous braking and turning.
   - Over-limit steering saturates lateral force and increases turn radius (understeer) rather than turning sharper.
   - `dt/2` convergence test agrees within tolerance; `1×` vs `2×` playback produces bit-identical state hashes at equal simulation time.
   - Changing driver strategy from `Balanced` to `Push` never alters physical tyre $\mu$.
