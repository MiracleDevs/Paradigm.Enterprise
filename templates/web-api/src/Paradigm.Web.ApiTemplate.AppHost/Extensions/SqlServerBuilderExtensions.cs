using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using System.Diagnostics;

namespace Paradigm.Web.ApiTemplate.AppHost.Extensions;

internal static class SqlServerBuilderExtensions
{
    public static IResourceBuilder<SqlServerServerResource> WithResetDatabaseCommand(
        this IResourceBuilder<SqlServerServerResource> sqlServer,
        IResourceBuilder<SqlServerDatabaseResource> database,
        IResourceBuilder<ContainerResource> databaseBootstrap)
    {
        var containerName = sqlServer.Resource.Annotations
            .OfType<ContainerNameAnnotation>()
            .SingleOrDefault()?.Name
            ?? throw new InvalidOperationException("The SQL Server resource must define a container name.");
        var volumeName = sqlServer.Resource.Annotations
            .OfType<ContainerMountAnnotation>()
            .SingleOrDefault(annotation => annotation.Type == ContainerMountType.Volume)?.Source
            ?? throw new InvalidOperationException("The SQL Server resource must define a named data volume.");

        sqlServer.WithCommand(
            name: "reset-database",
            displayName: "Reset database",
            executeCommand: context => ResetDatabaseAsync(
                containerName,
                volumeName,
                sqlServer.Resource,
                databaseBootstrap.Resource,
                context),
            commandOptions: new CommandOptions
            {
                ConfirmationMessage =
                    $"Delete local database '{database.Resource.DatabaseName}'? All local data will be lost.",
                Description = "Deletes and recreates the SQL Server volume, then restores and publishes the local database.",
                IconName = "Delete",
                IconVariant = IconVariant.Filled,
                IsHighlighted = true,
                UpdateState = context => context.ResourceSnapshot.HealthStatus is HealthStatus.Healthy
                    ? ResourceCommandState.Enabled
                    : ResourceCommandState.Disabled
            });

        return sqlServer;
    }

    private static async Task<ExecuteCommandResult> ResetDatabaseAsync(
        string containerName,
        string volumeName,
        SqlServerServerResource sqlServer,
        ContainerResource databaseBootstrap,
        ExecuteCommandContext context)
    {
        var commandService = context.Services.GetRequiredService<ResourceCommandService>();
        var sqlServerStop = await commandService.ExecuteCommandAsync(
            sqlServer,
            KnownResourceCommands.StopCommand,
            context.CancellationToken);
        if (!sqlServerStop.Success)
            return CommandResults.Failure($"Unable to stop SQL Server: {sqlServerStop.Message}");

        var containerLookup = await ExecuteDockerAsync(context.CancellationToken, "container", "inspect", containerName);
        if (containerLookup.ExitCode == 0)
        {
            var containerRemoval = await ExecuteDockerAsync(context.CancellationToken, "container", "rm", "--force", containerName);
            if (containerRemoval.ExitCode != 0)
                return CommandResults.Failure($"Unable to remove database container '{containerName}': {containerRemoval.StandardError}");
        }

        var volumeLookup = await ExecuteDockerAsync(
            context.CancellationToken,
            "volume",
            "ls",
            "--filter",
            $"name=^{volumeName}$",
            "--format",
            "{{.Name}}");

        if (volumeLookup.ExitCode != 0)
            return CommandResults.Failure($"Unable to check database volume '{volumeName}': {volumeLookup.StandardError}");

        if (!string.IsNullOrWhiteSpace(volumeLookup.StandardOutput))
        {
            var volumeRemoval = await ExecuteDockerAsync(context.CancellationToken, "volume", "rm", volumeName);
            if (volumeRemoval.ExitCode != 0)
                return CommandResults.Failure($"Unable to remove database volume '{volumeName}': {volumeRemoval.StandardError}");
        }

        var sqlServerStart = await commandService.ExecuteCommandAsync(
            sqlServer,
            KnownResourceCommands.StartCommand,
            context.CancellationToken);

        if (!sqlServerStart.Success)
            return CommandResults.Failure($"Unable to start SQL Server: {sqlServerStart.Message}");

        var bootstrapStart = await commandService.ExecuteCommandAsync(
            databaseBootstrap,
            KnownResourceCommands.StartCommand,
            context.CancellationToken);

        if (!bootstrapStart.Success)
            return CommandResults.Failure($"Unable to start database restoration: {bootstrapStart.Message}");

        return CommandResults.Success("Database volume was recreated and restoration was started.");
    }

    private static async Task<DockerCommandResult> ExecuteDockerAsync(
        CancellationToken cancellationToken,
        params string[] arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("docker")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };

        foreach (var argument in arguments)
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        if (!process.Start())
            return new DockerCommandResult(-1, string.Empty, "Unable to start Docker.");

        var standardOutputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var standardErrorTask = process.StandardError.ReadToEndAsync(cancellationToken);

        await process.WaitForExitAsync(cancellationToken);

        return new DockerCommandResult(
            process.ExitCode,
            await standardOutputTask,
            await standardErrorTask);
    }

    private sealed record DockerCommandResult(int ExitCode, string StandardOutput, string StandardError);
}