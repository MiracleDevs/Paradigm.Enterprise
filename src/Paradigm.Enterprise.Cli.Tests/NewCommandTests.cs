namespace Paradigm.Enterprise.Cli.Tests;

[TestClass]
public sealed class NewCommandTests
{
    #region Public Methods

    [TestMethod]
    [DataRow("sqlserver")]
    [DataRow("postgresql")]
    [DataRow("mysql")]
    [DataRow("oracle")]
    public void Parser_accepts_each_database_and_feature_selection(string database)
    {
        Assert.IsTrue(CommandLine.TryParse(
            ["new", "--name", "Company.Product", "--database", database, "--aspire", "false", "--redis", "--storage", "false", "--no-interactive", "--dry-run"],
            out var parsed, out var error), error);
        var options = (NewOptions)parsed!.Options;
        Assert.AreEqual(database, options.Parameters["Database"]);
        Assert.AreEqual("true", options.Parameters["Redis"]);
        Assert.IsTrue(options.NonInteractive && options.DryRun);
    }

    [TestMethod]
    [DataRow("--database", "sqlite")]
    [DataRow("--aspire", "maybe")]
    [DataRow("--unknown", "true")]
    public void Parser_rejects_unsupported_options_and_values(string option, string value) =>
        Assert.IsFalse(CommandLine.TryParse(["new", option, value], out _, out _));

    [TestMethod]
    [DataRow("src/client")]
    [DataRow("src/client with spaces")]
    [DataRow("")]
    public void Parser_accepts_an_optional_client_path(string path)
    {
        Assert.IsTrue(CommandLine.TryParse(["new", "--name", "Product", "--client-path", path], out var parsed, out var error), error);
        Assert.AreEqual(path, ((NewOptions)parsed!.Options).Parameters["ClientPath"]);
    }

    [TestMethod]
    [DataRow("../client")]
    [DataRow("/tmp/client")]
    [DataRow("C:\\client")]
    [DataRow("src/../client")]
    [DataRow("src/client\nother")]
    public void Parser_rejects_client_paths_outside_the_repository(string path) =>
        Assert.IsFalse(CommandLine.TryParse(["new", "--client-path", path], out _, out _));

    [TestMethod]
    public void A_client_path_requires_a_value() =>
        Assert.IsFalse(CommandLine.TryParse(["new", "--client-path"], out _, out _));

    [TestMethod]
    public async Task Client_paths_are_forwarded_as_one_argument_and_empty_paths_are_omitted()
    {
        var calls = new List<IReadOnlyList<string>>();
        var handler = CreateHandler(calls);
        await handler.ExecuteAsync(new NewOptions("Product", "output", new Dictionary<string, string> { ["ClientPath"] = "src/client with spaces" }, DryRun: true), CancellationToken.None);
        var arguments = calls.Single().ToArray();
        Assert.AreEqual("src/client with spaces", arguments[Array.IndexOf(arguments, "--client-path") + 1]);
        calls.Clear();
        await handler.ExecuteAsync(new NewOptions("Product", "output", new Dictionary<string, string>(), DryRun: true), CancellationToken.None);
        Assert.IsFalse(calls.Single().Contains("--client-path"));
    }

    [TestMethod]
    public async Task Interactive_client_paths_are_text_instead_of_boolean_choices()
    {
        var calls = new List<IReadOnlyList<string>>();
        var values = WebApiTemplateCatalog.Default.Parameters.Where(parameter => parameter.Name != "ClientPath")
            .ToDictionary(parameter => parameter.Name, parameter => parameter.DefaultValue);
        using var input = new StringReader("src/client with spaces\nyes\n");
        var response = await CreateHandler(calls, input, interactive: true).ExecuteAsync(new NewOptions("Product", "output", values), CancellationToken.None);
        Assert.AreEqual("success", response.Status);
        var arguments = calls.Last().ToArray();
        Assert.AreEqual("src/client with spaces", arguments[Array.IndexOf(arguments, "--client-path") + 1]);
    }

    [TestMethod]
    public async Task Preview_uses_native_template_options_and_enables_aspire_for_redis()
    {
        var calls = new List<IReadOnlyList<string>>();
        var handler = CreateHandler(calls);
        var response = await handler.ExecuteAsync(new NewOptions("Company.Product", "output with spaces",
            new Dictionary<string, string> { ["Database"] = "mysql", ["Aspire"] = "false", ["Redis"] = "true" },
            DryRun: true), CancellationToken.None);
        Assert.AreEqual("success", response.Status);
        Assert.AreEqual(1, calls.Count);
        var arguments = calls[0].ToArray();
        Assert.AreEqual("mysql", arguments[Array.IndexOf(arguments, "--database") + 1]);
        Assert.AreEqual("true", arguments[Array.IndexOf(arguments, "--aspire") + 1]);
        Assert.IsTrue(arguments.Contains("--dry-run"));
        Assert.AreEqual(Path.GetFullPath("output with spaces"), arguments[Array.IndexOf(arguments, "--output") + 1]);
    }

    [TestMethod]
    public async Task Redirected_input_requires_a_name_without_starting_a_process()
    {
        var calls = new List<IReadOnlyList<string>>();
        var handler = CreateHandler(calls);
        await Assert.ThrowsAsync<ArgumentException>(() => handler.ExecuteAsync(
            new NewOptions(null, null, new Dictionary<string, string>()), CancellationToken.None));
        Assert.AreEqual(0, calls.Count);
    }

    [TestMethod]
    public async Task Interactive_cancel_previews_without_generating_files()
    {
        var calls = new List<IReadOnlyList<string>>();
        var values = WebApiTemplateCatalog.Default.Parameters.ToDictionary(parameter => parameter.Name, parameter => parameter.DefaultValue);
        using var input = new StringReader("n\n");
        var handler = CreateHandler(calls, input, interactive: true);
        var response = await handler.ExecuteAsync(new NewOptions("Canceled.App", "output", values), CancellationToken.None);
        Assert.AreEqual("success", response.Status);
        Assert.AreEqual(1, calls.Count);
        Assert.AreEqual("template-canceled", response.Results.Single().Kind);
    }

    [TestMethod]
    public async Task Failed_preview_prevents_generation()
    {
        var calls = 0;
        var handler = new NewCommandHandler(TextReader.Null, TextWriter.Null, true, (_, _) =>
        {
            calls++;
            return Task.FromResult((103, "", "Template not installed."));
        });
        var response = await handler.ExecuteAsync(new NewOptions("Company.Product", null, new Dictionary<string, string>()), CancellationToken.None);
        Assert.AreEqual("error", response.Status);
        Assert.AreEqual("PE9001", response.Diagnostics.Single().Code);
        Assert.AreEqual(1, calls);
    }

    [TestMethod]
    public async Task Interactive_selection_reprompts_invalid_values_and_generates_after_confirmation()
    {
        var calls = new List<IReadOnlyList<string>>();
        using var input = new StringReader("Product.App\n\ninvalid\noracle\nno\nyes\nno\nno\nno\nno\n\nyes\n");
        var handler = CreateHandler(calls, input, interactive: true);
        var response = await handler.ExecuteAsync(new NewOptions(null, null, new Dictionary<string, string>()), CancellationToken.None);
        Assert.AreEqual("success", response.Status);
        Assert.AreEqual(2, calls.Count);
        Assert.IsTrue(calls[0].Contains("--dry-run"));
        Assert.IsFalse(calls[1].Contains("--dry-run"));
        var arguments = calls[1].ToArray();
        Assert.AreEqual("oracle", arguments[Array.IndexOf(arguments, "--database") + 1]);
        Assert.AreEqual("true", arguments[Array.IndexOf(arguments, "--aspire") + 1]);
    }

    #endregion

    #region Private Methods

    private static NewCommandHandler CreateHandler(List<IReadOnlyList<string>> calls, TextReader? input = null, bool interactive = false) =>
        new(input ?? TextReader.Null, TextWriter.Null, !interactive, (arguments, _) =>
        {
            calls.Add(arguments.ToArray());
            return Task.FromResult((0, "Template preview or generation succeeded.", ""));
        });

    #endregion
}
