#nullable enable
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Paradigm.Enterprise.Aspire.Hosting.Tests;

/// <summary>Verifies infrastructure composition for Aspire 17 .NET project resources.</summary>
[TestFixture]
public sealed class ResourceConsumerHostingTests
{
    #region Public Methods

    /// <summary>Managed database connections and readiness waits reach a generic consumer.</summary>
    [TestCase("sqlserver", false)]
    [TestCase("sqlserver", true)]
    [TestCase("postgresql", false)]
    [TestCase("postgresql", true)]
    [TestCase("mysql", false)]
    [TestCase("mysql", true)]
    [TestCase("oracle", false)]
    [TestCase("oracle", true)]
    public async Task Managed_database_keeps_connection_and_readiness_for_generic_consumer(string engine, bool directConnection)
    {
        var builder = CreateBuilder();
        var reference = AddDatabase(builder, engine, ParadigmResourceMode.Managed, directConnection);
        var api = builder.AddResource(new DotnetProjectResource("api", Directory.GetCurrentDirectory()));
        IResourceBuilder<DotnetProjectResource> configured = api.WithParadigmInfrastructure(reference);
        var environment = await GetEnvironmentAsync(builder, api.Resource);
        Assert.Multiple(() =>
        {
            Assert.That(configured, Is.SameAs(api));
            Assert.That(environment.Keys.Contains("ConnectionStrings__SampleConnection", StringComparer.OrdinalIgnoreCase), Is.True);
            Assert.That(api.Resource.Annotations.OfType<WaitAnnotation>().Any(wait =>
                wait.Resource.Name == (directConnection ? "sampleconnection" : "database") &&
                wait.WaitType == WaitType.WaitUntilHealthy), Is.True);
        });
    }

    /// <summary>External database references add connection configuration without managed dependencies.</summary>
    [TestCase("sqlserver")]
    [TestCase("postgresql")]
    [TestCase("mysql")]
    [TestCase("oracle")]
    public async Task External_database_keeps_connection_without_readiness_wait(string engine)
    {
        var builder = CreateBuilder();
        var reference = AddDatabase(builder, engine, ParadigmResourceMode.External, false);
        var api = builder.AddResource(new DotnetProjectResource("api", Directory.GetCurrentDirectory()));
        reference.ConfigureConsumer(api);
        var environment = await GetEnvironmentAsync(builder, api.Resource);
        Assert.Multiple(() =>
        {
            Assert.That(environment.Keys.Contains("ConnectionStrings__SampleConnection", StringComparer.OrdinalIgnoreCase), Is.True);
            Assert.That(api.Resource.Annotations.OfType<WaitAnnotation>(), Is.Empty);
            Assert.That(builder.Resources.OfType<ContainerResource>(), Is.Empty);
        });
    }

    /// <summary>Managed cache and storage references retain their connection names and readiness waits.</summary>
    [TestCase("redis", "RedisCacheConnection", "redis")]
    [TestCase("blob", "BlobStorageConnection", "storage")]
    public async Task Cache_and_storage_support_generic_consumers(string kind, string connection, string dependency)
    {
        var builder = CreateBuilder();
        var reference = kind == "redis"
            ? builder.AddParadigmRedis(new ParadigmRedisOptions { ConnectionName = connection })
            : builder.AddParadigmBlobStorage(new ParadigmBlobStorageOptions { ConnectionName = connection });
        var api = builder.AddResource(new DotnetProjectResource("api", Directory.GetCurrentDirectory())).WithParadigmInfrastructure(reference);
        var environment = await GetEnvironmentAsync(builder, api.Resource);
        Assert.Multiple(() =>
        {
            Assert.That(environment.ContainsKey("ConnectionStrings__" + connection), Is.True);
            Assert.That(api.Resource.Annotations.OfType<WaitAnnotation>().Single().Resource.Name, Is.EqualTo(dependency));
        });
    }

    /// <summary>Optional configuration keeps secret values behind secret parameters for generic consumers.</summary>
    [Test]
    public async Task Optional_configuration_preserves_names_and_secret_parameters()
    {
        var builder = CreateBuilder();
        builder.Configuration["Feature:Name"] = "enabled";
        builder.Configuration["Auth:ApiKey"] = "test-secret";
        var api = builder.AddResource(new DotnetProjectResource("api", Directory.GetCurrentDirectory()))
            .WithOptionalSettings(builder.Configuration, "Feature:Name", "Feature:Missing")
            .WithOptionalSecrets(builder, builder.Configuration, new Dictionary<string, string> { ["Auth:ApiKey"] = "api-key" });
        var environment = await GetEnvironmentAsync(builder, api.Resource);
        Assert.Multiple(() =>
        {
            Assert.That(environment["Feature__Name"], Is.EqualTo("enabled"));
            Assert.That(environment.ContainsKey("Feature__Missing"), Is.False);
            Assert.That(environment["Auth__ApiKey"], Is.Not.EqualTo("test-secret"));
            Assert.That(builder.Resources.OfType<ParameterResource>().Single().Secret, Is.True);
        });
    }

    /// <summary>JavaScript client composition accepts service-discovery resources beyond legacy projects.</summary>
    [Test]
    public void JavaScript_client_references_a_nonlegacy_api_resource()
    {
        var builder = CreateBuilder();
        var api = builder.AddResource(new DotnetProjectResource("api", Directory.GetCurrentDirectory())).WithHttpEndpoint(targetPort: 7000);
        var client = builder.AddParadigmJavaScriptClient(new ParadigmJavaScriptClientOptions
        {
            Name = "client",
            WorkingDirectory = Directory.GetCurrentDirectory(),
            WaitForApis = true
        }, api);
        Assert.That(client.Resource.Annotations.OfType<WaitAnnotation>().Any(wait =>
            ReferenceEquals(wait.Resource, api.Resource) && wait.WaitType == WaitType.WaitUntilHealthy), Is.True);
    }

    /// <summary>The original JavaScript composition overload remains compatible with legacy projects.</summary>
    [Test]
    public void JavaScript_client_still_accepts_legacy_project_resources()
    {
        var builder = CreateBuilder();
        var api = builder.AddResource(new ProjectResource("legacy-api")).WithHttpEndpoint(targetPort: 7000);
        var client = builder.AddParadigmJavaScriptClient(new ParadigmJavaScriptClientOptions
        {
            Name = "client",
            WorkingDirectory = Directory.GetCurrentDirectory(),
            WaitForApis = true
        }, api);
        Assert.That(client.Resource.Annotations.OfType<WaitAnnotation>().Any(wait =>
            ReferenceEquals(wait.Resource, api.Resource) && wait.WaitType == WaitType.WaitUntilHealthy), Is.True);
    }

    #endregion

    #region Private Methods

    private static IDistributedApplicationBuilder CreateBuilder() =>
        DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });

    private static ParadigmResourceReference AddDatabase(
        IDistributedApplicationBuilder builder, string engine, ParadigmResourceMode mode, bool directConnection)
    {
        var resourceName = directConnection ? "sampleconnection" : "database";
        return engine switch
        {
            "sqlserver" => builder.AddParadigmSqlServerDatabase(new ParadigmSqlServerDatabaseOptions
            {
                DatabaseName = "appdb", ConnectionName = "SampleConnection", DatabaseResourceName = resourceName,
                Mode = mode, Password = "Test-model-password!9"
            }),
            "postgresql" => builder.AddParadigmPostgreSqlDatabase(new ParadigmPostgreSqlDatabaseOptions
            {
                DatabaseName = "appdb", ConnectionName = "SampleConnection", DatabaseResourceName = resourceName,
                Mode = mode, Password = "Test-model-password!9"
            }),
            "mysql" => builder.AddParadigmMySqlDatabase(new ParadigmMySqlDatabaseOptions
            {
                DatabaseName = "appdb", ConnectionName = "SampleConnection", DatabaseResourceName = resourceName,
                Mode = mode, Password = "Test-model-password!9"
            }),
            "oracle" => builder.AddParadigmOracleDatabase(new ParadigmOracleDatabaseOptions
            {
                DatabaseName = "appdb", ConnectionName = "SampleConnection", DatabaseResourceName = resourceName,
                Mode = mode, Password = "Test-model-password!9"
            }),
            _ => throw new ArgumentOutOfRangeException(nameof(engine))
        };
    }

    private static async Task<Dictionary<string, object>> GetEnvironmentAsync(IDistributedApplicationBuilder builder, IResource resource)
    {
        var environment = new Dictionary<string, object>();
        var context = new EnvironmentCallbackContext(builder.ExecutionContext, resource, environment, default);
        foreach (var callback in resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
            await callback.Callback(context);
        return environment;
    }

    #endregion
}
