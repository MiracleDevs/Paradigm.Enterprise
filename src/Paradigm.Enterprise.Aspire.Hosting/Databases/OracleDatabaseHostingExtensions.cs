using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace Paradigm.Enterprise.Aspire.Hosting;

/// <summary>Provides managed and external Oracle composition.</summary>
public static class OracleDatabaseHostingExtensions
{
    #region Public Methods

    /// <summary>Adds Oracle infrastructure and a connection reference for consumers.</summary>
    /// <param name="builder">The application builder.</param>
    /// <param name="options">The database configuration.</param>
    /// <returns>A connection reference that preserves database startup ordering.</returns>
    public static ParadigmResourceReference AddParadigmOracleDatabase(
        this IDistributedApplicationBuilder builder, ParadigmOracleDatabaseOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.DatabaseName);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ConnectionName);
        if (!Enum.IsDefined(options.Mode)) throw new ArgumentOutOfRangeException(nameof(options));
        if (options.Mode == ParadigmResourceMode.External)
        {
            var external = builder.AddConnectionString(options.ConnectionName);
            return new ParadigmResourceReference(project => project.WithReference(external));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(options.ServerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.DatabaseResourceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Password);
        var password = builder.AddParameter($"{options.ServerName}-password", options.Password, secret: true);
        var server = builder.AddOracle(options.ServerName, password, options.HostPort)
            .WithLifetime(ContainerLifetime.Persistent)
            .WithDataVolume(options.DataVolumeName);
        var database = server.AddDatabase(options.DatabaseResourceName, options.DatabaseName);
        if (options.DatabaseResourceName.Equals(options.ConnectionName, StringComparison.OrdinalIgnoreCase))
            return new ParadigmResourceReference(project => project.WithReference(database), project => project.WaitFor(database));

        var connection = builder.AddConnectionString(options.ConnectionName, database.Resource.ConnectionStringExpression);
        return new ParadigmResourceReference(project => project.WithReference(connection), project => project.WaitFor(database));
    }

    #endregion
}
