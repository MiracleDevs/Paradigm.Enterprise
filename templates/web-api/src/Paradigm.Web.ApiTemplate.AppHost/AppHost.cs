using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Configuration;
using Paradigm.Enterprise.Aspire.Hosting;
#if (!NonSqlServer)
//using Paradigm.Enterprise.Aspire.DatabaseBootstrap.SqlServer;
//using Paradigm.Web.ApiTemplate.AppHost.Extensions;
#endif

var builder = ParadigmDistributedApplication.CreateBuilder(args);
var databaseName = RequireSetting(builder.Configuration, "Database:Name", "Database__Name");
var databasePassword = RequireSetting(builder.Configuration, "Database:Password", "Database__Password");

#if (PostgreSql)
var databaseReference = builder.AddParadigmPostgreSqlDatabase(new ParadigmPostgreSqlDatabaseOptions
{
    DatabaseName = databaseName,
    Password = databasePassword,
    DatabaseResourceName = "sampleconnection",
    ConnectionName = "SampleConnection",
    DataVolumeName = "Paradigm.Web.ApiTemplate-postgres".ToLowerInvariant()
});
#elif (MySql)
var databaseReference = builder.AddParadigmMySqlDatabase(new ParadigmMySqlDatabaseOptions
{
    DatabaseName = databaseName,
    Password = databasePassword,
    DatabaseResourceName = "sampleconnection",
    ConnectionName = "SampleConnection",
    DataVolumeName = "Paradigm.Web.ApiTemplate-mysql".ToLowerInvariant()
});
#elif (Oracle)
var databaseReference = builder.AddParadigmOracleDatabase(new ParadigmOracleDatabaseOptions
{
    DatabaseName = databaseName,
    Password = databasePassword,
    DatabaseResourceName = "sampleconnection",
    ConnectionName = "SampleConnection",
    DataVolumeName = "Paradigm.Web.ApiTemplate-oracle".ToLowerInvariant()
});
#else
var databaseReference = builder.AddParadigmSqlServerDatabase(new ParadigmSqlServerDatabaseOptions
{
    DatabaseName = databaseName,
    Password = databasePassword,
    ServerName = "sqlserver",
    DatabaseResourceName = "sampleconnection",
    ConnectionName = "SampleConnection",
    DataVolumeName = "Paradigm.Web.ApiTemplate-mssql".ToLowerInvariant(),
    HostPort = 14342,
    Lifetime = ContainerLifetime.Session
});
var sqlServer = databaseReference.Server ?? throw new InvalidOperationException("A managed SQL Server resource is required.");
var database = databaseReference.Database ?? throw new InvalidOperationException("A managed database resource is required.");
var databasePasswordResource = databaseReference.Password ?? throw new InvalidOperationException("A managed SQL Server password is required.");
sqlServer
    .WithContainerName("Paradigm.Web.ApiTemplate-mssql".ToLowerInvariant())
    .WithEndpoint("tcp", endpoint =>
    {
        endpoint.IsProxied = true;
    });

databasePasswordResource.WithParentRelationship(sqlServer);

// Optional SQL Server image: supply the repository's docker/mssql.dockerfile first.
//sqlServer
//    .WithDockerfile("../../../docker", "mssql.dockerfile")
//    .WithImageTag("latest");

// Optional database explorer.
//builder.AddContainer("database-explorer", "dbgate/dbgate")
//    .WithContainerName("Paradigm.Web.ApiTemplate-database-explorer".ToLowerInvariant())
//    .WithHttpEndpoint(targetPort: 3000, name: "http")
//    .WithEnvironment("CONNECTIONS", "mssql")
//    .WithEnvironment("LABEL_mssql", "Paradigm.Web.ApiTemplate SQL Server")
//    .WithEnvironment("ENGINE_mssql", "mssql@dbgate-plugin-mssql")
//    .WithEnvironment("SERVER_mssql", "sqlserver")
//    .WithEnvironment("PORT_mssql", "1433")
//    .WithEnvironment("DATABASE_mssql", databaseName)
//    .WithEnvironment("USER_mssql", "sa")
//    .WithEnvironment("PASSWORD_mssql", databasePasswordResource)
//    .WithReference(sqlServer)
//    .WaitFor(sqlServer)
//    .WithParentRelationship(sqlServer);

#endif

#if (Storage)
var storage = builder.AddAzureStorage("storage")
    .RunAsEmulator(emulator => emulator
        .WithContainerName("Paradigm.Web.ApiTemplate-storage-emulator".ToLowerInvariant())
        .WithDataVolume("Paradigm.Web.ApiTemplate-azurite-data".ToLowerInvariant())
        .WithLifetime(ContainerLifetime.Session)
        .WithBlobPort(10010)
        .WithQueuePort(10011)
        .WithTablePort(10012)
        .WithArgs("--skipApiVersionCheck"));

var blobStorage = storage.AddBlobs("BlobStorageConnection")
    .WithParentRelationship(storage);

//var storageExplorer = builder
//    .AddContainer("storage-explorer", "sebagomez/azurestorageexplorer")
//    .WithContainerName("Paradigm.Web.ApiTemplate-storage-explorer".ToLowerInvariant())
//    .WithHttpEndpoint(targetPort: 8080, name: "http")
//    .WithEnvironment("AZURITE", "true")
//    .WithEnvironment("AZURE_STORAGE_CONNECTIONSTRING", blobStorage.Resource.ConnectionStringExpression)
//    .WithReference(blobStorage)
//    .WaitFor(storage)
//    .WithParentRelationship(storage);

#endif

#if (Redis)
var redis = builder.AddRedis("redis", port: 6380)
    .WithContainerName("Paradigm.Web.ApiTemplate-redis-cache".ToLowerInvariant())
    .WithPassword(null);

var redisCacheConnection = builder.AddConnectionString("RedisCacheConnection", redis.Resource.ConnectionStringExpression)
    .WithParentRelationship(redis);

#endif

#if (!NonSqlServer)
// Optional database bootstrap: the template does not include a database project,
// DACPAC/BACPAC, or docker/DatabaseBootstrap/Dockerfile. Supply these before enabling
// the bootstrap, reset command, and API completion wait together.
//var publishOnStart = builder.Configuration.GetValue<bool>("Database:PublishOnStart");
//var databaseBootstrap = builder.AddSqlServerDatabaseBootstrap(
//    database,
//    sqlServer,
//    databasePasswordResource,
//    new SqlServerDatabaseBootstrapOptions
//    {
//        DockerBuildContext = "../../../",
//        DockerfilePath = "docker/DatabaseBootstrap/Dockerfile",
//        ContainerName = "Paradigm.Web.ApiTemplate-database-bootstrap".ToLowerInvariant(),
//        DatabaseName = databaseName,
//        SqlServerHost = "sqlserver",
//        PublishOnStart = publishOnStart
//    })
//    .WithImageTag("latest");
//
//sqlServer.WithResetDatabaseCommand(database, databaseBootstrap);

#endif

var api = builder.AddDotnetProject("api", "../Paradigm.Web.ApiTemplate.WebApi/Paradigm.Web.ApiTemplate.WebApi.csproj",
        options => options.LaunchProfileName = "https")
    .WithParadigmInfrastructure(databaseReference);
#if (!NonSqlServer)
//api.WaitForCompletion(databaseBootstrap);
#endif
#if (Redis)
api.WithReference(redisCacheConnection).WaitFor(redis);
#endif
#if (Storage)
api.WithReference(blobStorage).WaitFor(storage);
#endif
// Optional web client: supply package.json and its start script first.
// Keep client and Playwright execution opt-in after configuring their npm scripts.
#if (HasClientPath)
//var repositoryRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "../../.."));
//var clientDirectory = Path.GetFullPath(Path.Combine(repositoryRoot, "__CLIENT_PATH_JSON__"));
#else
// Set the client directory before enabling these examples (for example, src/client).
//var clientDirectory = "<absolute-client-directory>";
#endif
//var client = builder.AddParadigmJavaScriptClient(
//    new ParadigmJavaScriptClientOptions
//    {
//        Name = "client",
//        WorkingDirectory = clientDirectory,
//        HostPort = 4202,
//        TargetPort = 4202
//    },
//    api);

// Optional Playwright runner: enable the client above and supply its
// test:e2e:dashboard npm script and Playwright configuration first.
//var e2eTests = builder.AddExecutable("e2e-tests", "npm", clientDirectory, "run", "test:e2e:dashboard")
//    .WithExplicitStart()
//    .WaitFor(client)
//    .WaitFor(api)
//    .WithParentRelationship(client);
//
//#pragma warning disable ASPIREPROCESSCOMMAND001
//e2eTests.WithProcessCommand(
//    "show-playwright-report",
//    "Show Playwright Report",
//    _ => new ProcessCommandSpec("npx")
//    {
//        Arguments = ["playwright", "show-report"],
//        WorkingDirectory = clientDirectory
//    });
//#pragma warning restore ASPIREPROCESSCOMMAND001

builder.Build().Run();

static string RequireSetting(IConfiguration configuration, params string[] keys)
{
    foreach (var key in keys)
    {
        var value = configuration[key];
        if (!string.IsNullOrWhiteSpace(value)) return value;
    }

    throw new InvalidOperationException($"Missing required setting. Checked keys: {string.Join(", ", keys)}.");
}
