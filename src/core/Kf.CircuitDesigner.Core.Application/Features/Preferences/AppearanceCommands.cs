using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Preferences;
using Kf.CircuitDesigner.Core.Domain.Vehicles;
using Kf.CircuitDesigner.Core.Shared;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Preferences;

public sealed record AppearanceViewModel(
    ThemeAccentPreset ActiveAccent,
    IReadOnlyList<ThemeAccentPreset> Presets,
    IReadOnlyDictionary<string, VehicleLiveryOverride> VehicleLiveries);

public sealed class GetAppearancePreferences
{
    public sealed record Query : IRequest<AppearanceViewModel>;

    public sealed class Handler(IUserPreferencesStore store) : IRequestHandler<Query, AppearanceViewModel>
    {
        public async Task<AppearanceViewModel> Handle(Query request, CancellationToken cancellationToken)
        {
            var prefs = await store.GetAppearanceAsync(cancellationToken);
            return new AppearanceViewModel(
                prefs.ResolveActiveAccent(),
                UserAppearancePreferences.AccentPresets,
                prefs.VehicleLiveries);
        }
    }
}

public sealed class SetThemeAccent
{
    public sealed record Command(string? PresetId, string? CustomHex = null) : IRequest<Result<AppearanceViewModel>>;

    public sealed class Handler(IUserPreferencesStore store) : IRequestHandler<Command, Result<AppearanceViewModel>>
    {
        public async Task<Result<AppearanceViewModel>> Handle(Command request, CancellationToken cancellationToken)
        {
            var prefs = await store.GetAppearanceAsync(cancellationToken);
            var result = !string.IsNullOrWhiteSpace(request.CustomHex)
                ? prefs.SetCustomAccent(request.CustomHex)
                : prefs.SetAccentPreset(request.PresetId ?? string.Empty);

            if (result.IsFailure)
            {
                return Result<AppearanceViewModel>.Failure(result.ErrorCode!, result.ErrorMessage!);
            }

            await store.SaveAppearanceAsync(prefs, cancellationToken);
            return Result<AppearanceViewModel>.Success(new AppearanceViewModel(
                prefs.ResolveActiveAccent(),
                UserAppearancePreferences.AccentPresets,
                prefs.VehicleLiveries));
        }
    }
}

public sealed class SetVehicleLivery
{
    public sealed record Command(string VehicleProfileId, string PrimaryHex, string SecondaryHex)
        : IRequest<Result<VehicleLiveryOverride>>;

    public sealed class Handler(IUserPreferencesStore store) : IRequestHandler<Command, Result<VehicleLiveryOverride>>
    {
        public async Task<Result<VehicleLiveryOverride>> Handle(Command request, CancellationToken cancellationToken)
        {
            // Enforce domain rule: only existing vehicle classes can receive a livery override; category/grade/specs are never editable.
            if (VehicleProfileCatalog.All.All(v => !string.Equals(v.Profile.Id, request.VehicleProfileId, StringComparison.OrdinalIgnoreCase)))
            {
                return Result<VehicleLiveryOverride>.Failure("unknown-vehicle", $"Vehicle class '{request.VehicleProfileId}' does not exist.");
            }

            var prefs = await store.GetAppearanceAsync(cancellationToken);
            var updated = prefs.SetVehicleLivery(request.VehicleProfileId, request.PrimaryHex, request.SecondaryHex);
            if (updated.IsFailure)
            {
                return updated;
            }

            await store.SaveAppearanceAsync(prefs, cancellationToken);
            return updated;
        }
    }
}

public sealed class ResetVehicleLivery
{
    public sealed record Command(string VehicleProfileId) : IRequest<Unit>;

    public sealed class Handler(IUserPreferencesStore store) : IRequestHandler<Command, Unit>
    {
        public async Task<Unit> Handle(Command request, CancellationToken cancellationToken)
        {
            var prefs = await store.GetAppearanceAsync(cancellationToken);
            prefs.ResetVehicleLivery(request.VehicleProfileId);
            await store.SaveAppearanceAsync(prefs, cancellationToken);
            return Unit.Value;
        }
    }
}
