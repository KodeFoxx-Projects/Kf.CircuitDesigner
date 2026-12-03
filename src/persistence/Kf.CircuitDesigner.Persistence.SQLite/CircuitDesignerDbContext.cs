using Kf.CircuitDesigner.Persistence.SQLite.Entities;
using Microsoft.EntityFrameworkCore;

namespace Kf.CircuitDesigner.Persistence.SQLite;

public sealed class CircuitDesignerDbContext(DbContextOptions<CircuitDesignerDbContext> options) : DbContext(options)
{
    public DbSet<TrackProjectEntity> TrackProjects => Set<TrackProjectEntity>();
    public DbSet<UserPreferenceEntity> UserPreferences => Set<UserPreferenceEntity>();
    public DbSet<SessionLogEntity> SessionLogs => Set<SessionLogEntity>();
    public DbSet<DriverProfileEntity> DriverProfiles => Set<DriverProfileEntity>();
    public DbSet<LearnedTrajectoryEntity> LearnedTrajectories => Set<LearnedTrajectoryEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TrackProjectEntity>(entity =>
        {
            entity.ToTable("track_projects");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.DraftJson).IsRequired();
            entity.HasIndex(x => x.UpdatedAtUtc);
        });

        modelBuilder.Entity<UserPreferenceEntity>(entity =>
        {
            entity.ToTable("user_preferences");
            entity.HasKey(x => x.Key);
            entity.Property(x => x.Key).HasMaxLength(100).IsRequired();
            entity.Property(x => x.PayloadJson).IsRequired();
        });

        modelBuilder.Entity<SessionLogEntity>(entity =>
        {
            entity.ToTable("session_logs");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.TrackName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.VehicleProfileId).HasMaxLength(80).IsRequired();
            entity.Property(x => x.ProgramMode).HasMaxLength(40).IsRequired();
            entity.Property(x => x.PayloadJson).IsRequired();
            entity.HasIndex(x => new { x.TrackDraftId, x.StartedAtUtc });
        });

        modelBuilder.Entity<DriverProfileEntity>(entity =>
        {
            entity.ToTable("driver_profiles");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.PayloadJson).IsRequired();
        });

        modelBuilder.Entity<LearnedTrajectoryEntity>(entity =>
        {
            entity.ToTable("learned_trajectories");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.GeometryHash).HasMaxLength(128).IsRequired();
            entity.Property(x => x.VehicleProfileId).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Circumstance).HasMaxLength(40).IsRequired();
            entity.Property(x => x.PayloadJson).IsRequired();
            entity.HasIndex(x => new { x.GeometryHash, x.VehicleProfileId });
        });
    }
}
