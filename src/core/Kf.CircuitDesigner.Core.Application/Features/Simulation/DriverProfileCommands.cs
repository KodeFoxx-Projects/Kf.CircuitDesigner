using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Core.Shared;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Simulation;

public sealed class ListDriverProfiles
{
    public sealed record Query : IRequest<IReadOnlyList<DriverProfile>>;

    public sealed class Handler(IDriverProfileStore store) : IRequestHandler<Query, IReadOnlyList<DriverProfile>>
    {
        public async Task<IReadOnlyList<DriverProfile>> Handle(Query request, CancellationToken cancellationToken)
        {
            var custom = await store.ListCustomAsync(cancellationToken);
            var combined = new List<DriverProfile>(DriverProfileCatalog.BuiltIn.Count + custom.Count);
            combined.AddRange(DriverProfileCatalog.BuiltIn);
            combined.AddRange(custom);
            return combined;
        }
    }
}

public sealed class SaveDriverProfile
{
    public sealed record Command(
        string Name,
        string Code,
        double BrakingSkill,
        double CorneringSkill,
        double ExitSkill,
        double TyreManagement,
        double Variability,
        double Aggression,
        string? ExistingId = null) : IRequest<Result<DriverProfile>>;

    public sealed class Handler(IDriverProfileStore store) : IRequestHandler<Command, Result<DriverProfile>>
    {
        public async Task<Result<DriverProfile>> Handle(Command request, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                return Result<DriverProfile>.Failure("invalid_name", "Driver name cannot be empty.");

            var id = string.IsNullOrWhiteSpace(request.ExistingId)
                ? $"driver-custom-{Guid.NewGuid():N}"[..24]
                : request.ExistingId;

            if (DriverProfileCatalog.BuiltIn.Any(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase)))
                return Result<DriverProfile>.Failure("immutable_builtin", "Built-in driver profiles cannot be overwritten.");

            var profile = new DriverProfile
            {
                Id = id,
                Name = request.Name,
                Code = request.Code,
                ArchetypeLabel = DeriveArchetype(request.BrakingSkill, request.CorneringSkill, request.ExitSkill, request.TyreManagement, request.Variability),
                IsBuiltIn = false,
                BrakingSkill = request.BrakingSkill,
                CorneringSkill = request.CorneringSkill,
                ExitSkill = request.ExitSkill,
                TyreManagement = request.TyreManagement,
                Variability = request.Variability,
                Aggression = request.Aggression
            }.Normalized();

            await store.SaveCustomAsync(profile, cancellationToken);
            return Result<DriverProfile>.Success(profile);
        }

        private static string DeriveArchetype(double brk, double crn, double exit, double tyre, double var)
        {
            if (var <= 0.03) return "CUSTOM BENCHMARK";
            if (brk >= crn && brk >= exit && brk >= 0.96) return "LATE BRAKER";
            if (crn >= brk && crn >= exit && crn >= 0.96) return "CORNER CARVER";
            if (exit >= brk && exit >= crn && exit >= 0.96) return "EXIT SPECIALIST";
            if (tyre >= 0.97) return "TYRE MANAGER";
            return var >= 0.45 ? "LIVELY RACER" : "ALL-ROUNDER";
        }
    }
}

public sealed class DeleteDriverProfile
{
    public sealed record Command(string Id) : IRequest<Result<bool>>;

    public sealed class Handler(IDriverProfileStore store) : IRequestHandler<Command, Result<bool>>
    {
        public async Task<Result<bool>> Handle(Command request, CancellationToken cancellationToken)
        {
            if (DriverProfileCatalog.BuiltIn.Any(d => string.Equals(d.Id, request.Id, StringComparison.OrdinalIgnoreCase)))
                return Result<bool>.Failure("immutable_builtin", "Built-in driver profiles cannot be deleted.");

            await store.DeleteCustomAsync(request.Id, cancellationToken);
            return Result<bool>.Success(true);
        }
    }
}
