namespace Paradigm.Enterprise.Aspire.Hosting;

/// <summary>Configures a managed or external MySQL database dependency.</summary>
public sealed class ParadigmMySqlDatabaseOptions
{
    #region Properties

    /// <summary>Gets the infrastructure ownership mode.</summary>
    public ParadigmResourceMode Mode { get; init; } = ParadigmResourceMode.Managed;

    /// <summary>Gets the server resource name.</summary>
    public string ServerName { get; init; } = "mysql";

    /// <summary>Gets the database resource name.</summary>
    public string DatabaseResourceName { get; init; } = "database";

    /// <summary>Gets the connection-string name supplied to consumers.</summary>
    public string ConnectionName { get; init; } = "DatabaseConnection";

    /// <summary>Gets the physical database name.</summary>
    public required string DatabaseName { get; init; }

    /// <summary>Gets the managed server's root password.</summary>
    public string? Password { get; init; }

    /// <summary>Gets the persistent Docker volume name.</summary>
    public string? DataVolumeName { get; init; }

    /// <summary>Gets an optional fixed host port.</summary>
    public int? HostPort { get; init; }

    #endregion
}
