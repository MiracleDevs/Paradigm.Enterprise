#nullable enable
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using NUnit.Framework;
using System;
using System.Linq;

namespace Paradigm.Enterprise.Aspire.Hosting.Tests;

/// <summary>Verifies managed and external MySQL and Oracle resource contracts without starting containers.</summary>
[TestFixture]
public sealed class ManagedDatabaseHostingTests
{
    #region Public Methods

    /// <summary>Managed resources preserve password secrecy, storage and database readiness ordering.</summary>
    [TestCase("mysql")]
    [TestCase("oracle")]
    public void Managed_database_has_secret_password_volume_and_consumer_wait(string engine)
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
        var reference = AddDatabase(builder, engine, ParadigmResourceMode.Managed, "DatabaseConnection", "Secret-for-model-only!9");
        var api = builder.AddResource(new ProjectResource("api"));
        reference.ConfigureConsumer(api);
        var server = builder.Resources.Single(resource => resource.Name == engine);
        var password = builder.Resources.OfType<ParameterResource>().Single();
        Assert.Multiple(() =>
        {
            Assert.That(password.Secret, Is.True);
            Assert.That(server.Annotations.OfType<ContainerMountAnnotation>().Single().Type, Is.EqualTo(ContainerMountType.Volume));
            Assert.That(server.Annotations.OfType<ContainerLifetimeAnnotation>().Single().Lifetime, Is.EqualTo(ContainerLifetime.Persistent));
            Assert.That(api.Resource.Annotations.OfType<WaitAnnotation>().Any(wait => wait.Resource.Name == "database"), Is.True);
            Assert.That(builder.Resources.Any(resource => resource.Name == "DatabaseConnection"), Is.True);
        });
    }

    /// <summary>External mode creates no managed server, volume, password or bootstrap wait.</summary>
    [TestCase("mysql")]
    [TestCase("oracle")]
    public void External_database_only_creates_a_connection_reference(string engine)
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
        var reference = AddDatabase(builder, engine, ParadigmResourceMode.External, "SampleConnection", null);
        var api = builder.AddResource(new ProjectResource("api"));
        reference.ConfigureConsumer(api);
        Assert.Multiple(() =>
        {
            Assert.That(builder.Resources.OfType<ContainerResource>(), Is.Empty);
            Assert.That(builder.Resources.Select(resource => resource.Name), Is.EquivalentTo(new[] { "SampleConnection", "api" }));
            Assert.That(api.Resource.Annotations.OfType<WaitAnnotation>(), Is.Empty);
        });
    }

    /// <summary>Managed resources require an explicitly supplied password.</summary>
    [TestCase("mysql")]
    [TestCase("oracle")]
    public void Missing_managed_password_fails_before_resources_are_added(string engine)
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
        Assert.Throws<ArgumentNullException>(() => AddDatabase(builder, engine, ParadigmResourceMode.Managed, "SampleConnection", null));
        Assert.That(builder.Resources, Is.Empty);
    }

    #endregion

    #region Private Methods

    private static ParadigmResourceReference AddDatabase(IDistributedApplicationBuilder builder, string engine, ParadigmResourceMode mode, string connectionName, string? password) =>
        engine == "mysql"
            ? builder.AddParadigmMySqlDatabase(new ParadigmMySqlDatabaseOptions { DatabaseName = "appdb", ConnectionName = connectionName, Mode = mode, Password = password })
            : builder.AddParadigmOracleDatabase(new ParadigmOracleDatabaseOptions { DatabaseName = "appdb", ConnectionName = connectionName, Mode = mode, Password = password });

    #endregion
}
