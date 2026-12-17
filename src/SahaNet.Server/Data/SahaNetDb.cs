using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace SahaNet.Server.Data;

public sealed class SahaNetDb(DbContextOptions<SahaNetDb> options) : DbContext(options)
{
    public DbSet<SiteEntity> Sites => Set<SiteEntity>();
    public DbSet<SnapshotEntity> Snapshots => Set<SnapshotEntity>();
    public DbSet<IncidentEntity> Incidents => Set<IncidentEntity>();
    public DbSet<DiscoveredHostEntity> DiscoveredHosts => Set<DiscoveredHostEntity>();
    public DbSet<AlertLogEntity> AlertLog => Set<AlertLogEntity>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // Okunan zamanlar her zaman UTC sayılır (SQLite Kind'ı kaybeder, Npgsql UTC ister)
        builder.Properties<DateTime>().HaveConversion<UtcConverter>();
        builder.Properties<DateTime?>().HaveConversion<NullableUtcConverter>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        var jsonType = Database.IsNpgsql() ? "jsonb" : null;

        b.Entity<SiteEntity>(e =>
        {
            e.ToTable("sites");
            e.HasKey(x => x.Id);
            e.Property(x => x.LinkType).HasConversion<string>();
            if (jsonType is not null)
            {
                e.Property(x => x.LastSnapshotJson).HasColumnType(jsonType);
                e.Property(x => x.LastDiagnosisJson).HasColumnType(jsonType);
            }
        });

        b.Entity<SnapshotEntity>(e =>
        {
            e.ToTable("snapshots");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.SiteId, x.BootId, x.Seq }).IsUnique();
            e.HasIndex(x => new { x.SiteId, x.MeasuredAt });
            if (jsonType is not null) e.Property(x => x.Payload).HasColumnType(jsonType);
        });

        b.Entity<IncidentEntity>(e =>
        {
            e.ToTable("incidents");
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasConversion<string>();
            e.Property(x => x.Severity).HasConversion<string>();
            e.HasIndex(x => new { x.SiteId, x.ResolvedAt });
        });

        b.Entity<DiscoveredHostEntity>(e =>
        {
            e.ToTable("discovered_hosts");
            e.HasKey(x => new { x.SiteId, x.Ip });
        });

        b.Entity<AlertLogEntity>(e =>
        {
            e.ToTable("alert_log");
            e.HasKey(x => x.Id);
        });

        // Sütun adları snake_case (bölüm 10)
        foreach (var entity in b.Model.GetEntityTypes())
            foreach (var property in entity.GetProperties())
                property.SetColumnName(ToSnake(property.Name));
    }

    private static string ToSnake(string name)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0) sb.Append('_');
            sb.Append(char.ToLowerInvariant(name[i]));
        }
        return sb.ToString();
    }

    private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(
        v => v.ToUniversalTime(), v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    private sealed class NullableUtcConverter() : ValueConverter<DateTime?, DateTime?>(
        v => v.HasValue ? v.Value.ToUniversalTime() : v,
        v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);
}
