namespace Paradigm.Enterprise.Cli;

internal sealed record TemplateParameter(
    string Name, string Option, string Label, string Description, string DefaultValue, IReadOnlyList<string> Choices, string DataType)
{
    #region Properties

    public bool IsBoolean => DataType == "bool";

    #endregion

    #region Public Methods

    public string Normalize(string value)
    {
        if (DataType == "string")
        {
            value = value.Trim().Replace('\\', '/');
            if (Name == "ClientPath" && value.Length > 0 &&
                (value.StartsWith('/') || value.Contains(':') || value.IndexOfAny(['\r', '\n', '\0']) >= 0 ||
                 value == "." || value.Split('/').Any(segment => segment == "..")))
                throw new ArgumentException("--client-path must be a relative directory inside the repository, such as src/client.");
            return value;
        }
        if (Choices.Count > 0)
            return Choices.FirstOrDefault(choice => choice.Equals(value, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"--{Option} must be one of: {string.Join(", ", Choices)}.");
        return bool.TryParse(value, out var boolean)
            ? boolean.ToString().ToLowerInvariant()
            : throw new ArgumentException($"--{Option} must be true or false.");
    }

    #endregion
}
