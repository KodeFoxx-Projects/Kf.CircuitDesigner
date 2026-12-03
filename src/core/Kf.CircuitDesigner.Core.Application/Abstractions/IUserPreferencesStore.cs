using Kf.CircuitDesigner.Core.Domain.Preferences;

namespace Kf.CircuitDesigner.Core.Application.Abstractions;

public interface IUserPreferencesStore
{
    Task<UserAppearancePreferences> GetAppearanceAsync(CancellationToken cancellationToken = default);
    Task SaveAppearanceAsync(UserAppearancePreferences preferences, CancellationToken cancellationToken = default);
}
