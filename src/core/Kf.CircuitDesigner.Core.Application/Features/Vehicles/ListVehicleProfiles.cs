using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Vehicles;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Vehicles;

/// <summary>
/// Returns immutable vehicle classes merged with any user-customized livery colors persisted in SQLite.
/// Vehicle grade/category and physical parameters remain strictly immutable.
/// </summary>
public sealed class ListVehicleProfiles
{
    public sealed record Query : IRequest<IReadOnlyList<VehicleProfileDescriptor>>;

    public sealed class Handler(IUserPreferencesStore preferencesStore)
        : IRequestHandler<Query, IReadOnlyList<VehicleProfileDescriptor>>
    {
        public async Task<IReadOnlyList<VehicleProfileDescriptor>> Handle(Query request, CancellationToken cancellationToken)
        {
            var prefs = await preferencesStore.GetAppearanceAsync(cancellationToken);
            var list = new List<VehicleProfileDescriptor>(VehicleProfileCatalog.All.Count);

            foreach (var item in VehicleProfileCatalog.All)
            {
                if (prefs.VehicleLiveries.TryGetValue(item.Profile.Id, out var custom))
                {
                    list.Add(item with { ColorStartHex = custom.PrimaryHex, ColorEndHex = custom.SecondaryHex });
                }
                else
                {
                    list.Add(item);
                }
            }

            return list;
        }
    }
}
