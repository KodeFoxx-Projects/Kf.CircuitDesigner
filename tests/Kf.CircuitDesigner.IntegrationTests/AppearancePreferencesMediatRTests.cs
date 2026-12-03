using Kf.CircuitDesigner.Core.Application;
using Kf.CircuitDesigner.Core.Application.Features.Preferences;
using Kf.CircuitDesigner.Core.Application.Features.Vehicles;
using Kf.CircuitDesigner.Persistence.SQLite;
using MediatR;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Kf.CircuitDesigner.IntegrationTests;

public sealed class AppearancePreferencesMediatRTests
{
    [Fact]
    public async Task AccentAndVehicleLivery_PersistInPhysicalSqlite_WhileCarCategoryRemainsImmutable()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "kf-circuitdesigner-prefs", Guid.NewGuid().ToString("N"));
        var dbPath = Path.Combine(tempDir, "prefs.db");

        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services
                .AddAndConfigureApplication()
                .AddAndConfigureSqlite(dbPath);

            await using var provider = services.BuildServiceProvider();
            var mediator = provider.GetRequiredService<IMediator>();

            // 1. Change theme accent via CQRS
            var accentRes = await mediator.Send(new SetThemeAccent.Command("silver-teal"));
            Assert.True(accentRes.IsSuccess);
            Assert.Equal("#00D2BE", accentRes.Value!.ActiveAccent.AccentHex);

            var reloadedAppearance = await mediator.Send(new GetAppearancePreferences.Query());
            Assert.Equal("silver-teal", reloadedAppearance.ActiveAccent.Id);

            // 2. Customize GT3 livery colour via CQRS
            var liveryRes = await mediator.Send(new SetVehicleLivery.Command("gt3-endurance", "#7C3AED", "#3B0764"));
            Assert.True(liveryRes.IsSuccess);

            var vehicles = await mediator.Send(new ListVehicleProfiles.Query());
            var gt3 = Assert.Single(vehicles, v => v.Profile.Id == "gt3-endurance");
            Assert.Equal("#7C3AED", gt3.ColorStartHex);
            Assert.Equal("GT ENDURANCE", gt3.CategoryLabel); // Grade/category stays strictly immutable
            Assert.Equal(1285, gt3.Profile.MassKg);

            // 3. Reject unknown vehicle class
            var invalidVehicle = await mediator.Send(new SetVehicleLivery.Command("fake-class", "#FFFFFF", "#000000"));
            Assert.True(invalidVehicle.IsFailure);
            Assert.Equal("unknown-vehicle", invalidVehicle.ErrorCode);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
