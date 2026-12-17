using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace SahaNet.Server.Data;

/// <summary>Veritabanı sağlayıcısını seçer; varsayılan PostgreSQL, testler SQLite ile değiştirir.</summary>
public interface IDbProviderConfigurator
{
    void Configure(DbContextOptionsBuilder options);
}

public sealed class NpgsqlProviderConfigurator(IConfiguration configuration) : IDbProviderConfigurator
{
    public void Configure(DbContextOptionsBuilder options)
    {
        var connectionString = configuration.GetConnectionString("SahaNet")
            ?? throw new InvalidOperationException("ConnectionStrings:SahaNet tanımlı değil.");
        options.UseNpgsql(connectionString);
    }
}

/// <summary>dotnet-ef migration üretimi için (veritabanına bağlanmaz).</summary>
public sealed class SahaNetDbFactory : IDesignTimeDbContextFactory<SahaNetDb>
{
    public SahaNetDb CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<SahaNetDb>()
            .UseNpgsql("Host=localhost;Database=sahanet;Username=sahanet;Password=sahanet")
            .Options;
        return new SahaNetDb(options);
    }
}
