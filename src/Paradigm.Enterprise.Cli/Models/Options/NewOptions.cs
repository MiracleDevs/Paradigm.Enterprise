namespace Paradigm.Enterprise.Cli;

internal sealed record NewOptions(
    string? Name, string? Output, IReadOnlyDictionary<string, string> Parameters,
    bool NonInteractive = false, bool DryRun = false, OutputFormat Format = OutputFormat.Text) : ICliCommandOptions
{
    #region Properties

    public string? Project => null;
    public string? Framework => null;

    #endregion
}
