using Aspire.Hosting.ApplicationModel;

namespace Paradigm.Enterprise.Aspire.Hosting;

/// <summary>
/// Represents a reusable infrastructure reference that can be attached to a project resource.
/// </summary>
public class ParadigmResourceReference
{
    #region Fields

    private readonly Action<IResourceBuilder<IResourceWithEnvironment>> _configureEnvironment;
    private readonly Action<IResourceBuilder<IResourceWithWaitSupport>>? _configureWait;

    #endregion

    #region Constructors

    internal ParadigmResourceReference(
        Action<IResourceBuilder<IResourceWithEnvironment>> configureEnvironment,
        Action<IResourceBuilder<IResourceWithWaitSupport>>? configureWait = null)
    {
        _configureEnvironment = configureEnvironment;
        _configureWait = configureWait;
    }

    #endregion

    #region Public Methods

    /// <summary>
    /// Attaches this dependency and its startup ordering to a project resource.
    /// </summary>
    /// <param name="project">The consuming project resource.</param>
    public void ConfigureConsumer(IResourceBuilder<ProjectResource> project)
        => ConfigureConsumer<ProjectResource>(project);

    /// <summary>
    /// Attaches this dependency and its startup ordering to a compatible resource.
    /// </summary>
    /// <typeparam name="TResource">The consuming resource type.</typeparam>
    /// <param name="project">The consuming resource.</param>
    public void ConfigureConsumer<TResource>(IResourceBuilder<TResource> project)
        where TResource : class, IResourceWithEnvironment, IResourceWithWaitSupport
    {
        ArgumentNullException.ThrowIfNull(project);

        _configureEnvironment(project);
        _configureWait?.Invoke(project);
    }

    #endregion
}
