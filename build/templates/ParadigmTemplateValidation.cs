using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

// Bash owns orchestration. This SDK-only task handles structured files and bounded host probes.
public sealed class ParadigmTemplateValidation : Task
{
    #region Properties

    [Required]
    public string Operation { get; set; }

    [Required]
    public string RepositoryRoot { get; set; }

    private string Root => Path.GetFullPath(Input("ROOT"));
    private string SourceRoot => Path.GetFullPath(Input("SOURCE_ROOT", Path.Combine(RepositoryRoot, "templates/web-api/src")));
    private string Package => Path.GetFullPath(Input("PACKAGE"));
    private string Application => Input("APPLICATION", "TemplateValidation.Application");
    private string Database => Input("DATABASE", "sqlserver");
    private string Version => Input("VERSION", XmlFile(Path.Combine(RepositoryRoot, "build/Paradigm.Version.props")).Descendants("ParadigmEnterpriseVersion").Single().Value);
    private bool Redis => Flag("REDIS", false);
    private bool Storage => Flag("STORAGE", false);
    private bool Aspire => Flag("ASPIRE", true) || Redis || Storage;
    private bool Docs => Flag("API_DOCS", true);
    private bool Generator => Flag("CODE_GENERATOR", true);
    private bool Insights => Flag("APPLICATION_INSIGHTS", true);
    private string ClientPath => Input("CLIENT_PATH", string.Empty);

    #endregion

    #region Overrides

    public override bool Execute()
    {
        try
        {
            RepositoryRoot = Path.GetFullPath(RepositoryRoot);
            switch (Operation)
            {
                case "Prepare": Prepare(); break;
                case "CheckPackage": CheckPackage(); break;
                case "CheckGenerated": CheckGenerated(); break;
                case "CheckRestored": CheckRestored(); break;
                case "CheckNoPackages": CheckNoPackages(); break;
                case "TestHost": TestHost(); break;
                case "TestAppHost": TestAppHost(); break;
                case "PackageVariant": PackageVariant(); break;
                case "TestInventory": TestInventory(); break;
                default: throw new InvalidOperationException("Unknown validation operation: " + Operation);
            }
            return true;
        }
        catch (Exception exception)
        {
            Log.LogErrorFromException(exception, false);
            return false;
        }
    }

    #endregion

    #region Private Methods

    private static string Input(string name, string fallback = null)
    {
        var value = Environment.GetEnvironmentVariable("PARADIGM_TEMPLATE_" + name);
        if (!string.IsNullOrWhiteSpace(value)) return value;
        if (fallback != null) return fallback;
        throw new InvalidOperationException("PARADIGM_TEMPLATE_" + name + " is required.");
    }

    private static bool Flag(string name, bool fallback) => bool.Parse(Input(name, fallback ? "true" : "false"));
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private void Pass(string message) => Log.LogMessage(MessageImportance.High, "PASS: " + message);
    private static string JsonName(XElement element) => (string)element.Attribute("item") ?? element.Name.LocalName;
    private static XElement Member(XElement element, string name) => element.Elements().Single(child => JsonName(child) == name);
    private static string Value(XElement element, string name) => Member(element, name).Value;

    private static XElement Json(string text)
    {
        using (var reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(text.TrimStart('\uFEFF')), XmlDictionaryReaderQuotas.Max))
            return XElement.Load(reader);
    }

    private static XElement JsonFile(string path) => Json(File.ReadAllText(path));
    private static XDocument XmlFile(string path)
    {
        using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }
    private static XDocument XmlText(string text)
    {
        using (var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static string Hash(Stream stream)
    {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
    }
    private static string HashFile(string path) { using (var stream = File.OpenRead(path)) return Hash(stream); }
    private static string EntryText(ZipArchive archive, string path)
    {
        var entry = archive.GetEntry(path);
        Require(entry != null, "Package is missing " + path + ".");
        using (var reader = new StreamReader(entry.Open())) return reader.ReadToEnd();
    }

    private static string Relative(string root, string path) => path.Substring(root.TrimEnd(Path.DirectorySeparatorChar).Length + 1).Replace('\\', '/');
    private static IEnumerable<string> SourceFiles(string root) => Directory.GetFiles(root, "*", SearchOption.AllDirectories).Where(path =>
        !Relative(root, path).Split('/').Any(segment => new[] { "bin", "obj", ".vs" }.Contains(segment, StringComparer.OrdinalIgnoreCase)) &&
        !new[] { ".user", ".suo" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase));

    private void Prepare()
    {
        var metadata = JsonFile(Path.Combine(SourceRoot, ".template.config/template.json"));
        var sourceName = Value(metadata, "sourceName");
        var shortName = Value(metadata, "shortName");
        var solution = Value(Member(metadata, "primaryOutputs").Elements().First(), "path");
        var packageId = XmlFile(Path.Combine(SourceRoot, "../Paradigm.Enterprise.Templates.WebApi.csproj")).Descendants("PackageId").Single().Value;
        foreach (var value in new[] { sourceName, shortName, packageId })
            Require(Regex.IsMatch(value, @"\A[A-Za-z0-9_.-]+\z"), "Unexpected template identity value.");
        Require(solution == sourceName + ".slnx", "Expected the canonical source solution output.");
        File.WriteAllText(Path.Combine(Root, "metadata.txt"), string.Join("\n", new[] { sourceName, shortName, solution, packageId }) + "\n", new UTF8Encoding(false));
        var authoring = Path.Combine(Root, "authoring");
        foreach (var file in SourceFiles(SourceRoot))
        {
            var destination = Path.Combine(authoring, Relative(SourceRoot, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            File.Copy(file, destination);
        }
        var sources = new XElement("packageSources", new XElement("clear"));
        var mapping = new XElement("packageSourceMapping");
        AddSource(sources, mapping, "framework", Input("FRAMEWORK_PACKAGES"), "Paradigm.Enterprise.*");
        AddSource(sources, mapping, "nuget.org", "https://api.nuget.org/v3/index.json", "*");
        var cache = Input("GLOBAL_CACHE", "-");
        if (Directory.Exists(cache)) AddSource(sources, mapping, "existing-cache", cache, "*");
        new XDocument(new XElement("configuration", sources, mapping)).Save(Path.Combine(Root, "NuGet.Config"));
        Pass("isolated source copy, hidden metadata, and local framework source mapping");
    }

    private static void AddSource(XElement sources, XElement mapping, string key, string path, string pattern)
    {
        sources.Add(new XElement("add", new XAttribute("key", key), new XAttribute("value", path)));
        mapping.Add(new XElement("packageSource", new XAttribute("key", key), new XElement("package", new XAttribute("pattern", pattern))));
    }

    private void CheckPackage()
    {
        using (var file = File.OpenRead(Package))
        using (var archive = new ZipArchive(file, ZipArchiveMode.Read))
        {
            var source = SourceFiles(SourceRoot).ToArray();
            var expected = source.Select(path => "content/" + Relative(SourceRoot, path)).OrderBy(path => path, StringComparer.Ordinal).ToArray();
            var actual = archive.Entries.Where(entry => entry.FullName.StartsWith("content/", StringComparison.Ordinal) && !entry.FullName.EndsWith("/"))
                .Select(entry => entry.FullName).OrderBy(path => path, StringComparer.Ordinal).ToArray();
            Require(expected.SequenceEqual(actual), "Template package source inventory does not match the canonical source.");
            foreach (var path in source)
                using (var stream = archive.GetEntry("content/" + Relative(SourceRoot, path)).Open())
                    Require(Hash(stream) == HashFile(path), "Stale template content: " + Relative(SourceRoot, path));
            var spec = XmlText(EntryText(archive, archive.Entries.Single(entry => entry.FullName.EndsWith(".nuspec")).FullName));
            Require(spec.Descendants().Single(element => element.Name.LocalName == "id").Value == "Paradigm.Enterprise.Templates.WebApi" &&
                spec.Descendants().Single(element => element.Name.LocalName == "version").Value == Version &&
                (string)spec.Descendants().Single(element => element.Name.LocalName == "packageType").Attribute("name") == "Template", "Incorrect template package identity, version, or type.");
            var metadata = Json(EntryText(archive, "content/.template.config/template.json"));
            var ide = Json(EntryText(archive, "content/.template.config/ide.host.json"));
            var cli = Json(EntryText(archive, "content/.template.config/dotnetcli.host.json"));
            var parameters = Member(metadata, "symbols").Elements().Where(symbol => Value(symbol, "type") == "parameter").ToArray();
            Require(parameters.Length == 8, "Expected database, six features, and the optional client path.");
            foreach (var parameter in parameters)
            {
                var visible = Member(ide, "symbolInfo").Elements().Where(symbol => Value(symbol, "id") == JsonName(parameter) && Value(symbol, "isVisible") == "true").ToArray();
                Require(visible.Length == 1 && Value(Member(visible[0], "name"), "text") == Value(parameter, "displayName"), "Visual Studio parameter missing: " + JsonName(parameter));
                Require(Member(cli, "symbolInfo").Elements().Any(symbol => JsonName(symbol) == JsonName(parameter)), "CLI alias missing: " + JsonName(parameter));
            }
            Pass(source.Length + " exact package files, template identity, and matching IDE/CLI options");
        }
    }

    private string[] ProjectPaths() => XmlFile(Path.Combine(Root, Application + ".slnx")).Descendants("Project").Select(project => (string)project.Attribute("Path")).ToArray();

    private void CheckGenerated()
    {
        var metadata = JsonFile(Path.Combine(SourceRoot, ".template.config/template.json"));
        var sourceName = Value(metadata, "sourceName");
        var solution = XmlFile(Path.Combine(Root, Application + ".slnx"));
        var folders = solution.Root.Elements("Folder").Select(folder => ((string)folder.Attribute("Name")).Trim('/')).OrderBy(name => name).ToArray();
        Require(folders.SequenceEqual(new[] { "00.SolutionItems", "01.Shared", "02.Modules", "03.Hosts", "04.Tools", "05.Tests" }), "Noncanonical solution folders.");
        var projects = ProjectPaths();
        var expected = XmlFile(Path.Combine(SourceRoot, sourceName + ".slnx")).Descendants("Project").Select(project => (string)project.Attribute("Path"))
            .Where(path => (Aspire || !path.Contains(".AppHost/")) && (Generator || !path.Contains(".CodeGenerator/")))
            .Select(path => path.Replace(sourceName, Application)).OrderBy(path => path, StringComparer.Ordinal).ToArray();
        Require(projects.Distinct(StringComparer.Ordinal).Count() == projects.Length && projects.OrderBy(path => path, StringComparer.Ordinal).SequenceEqual(expected), "Generated solution project membership is incomplete or duplicated.");
        Require(Directory.GetFiles(Root, "Directory.Packages.props", SearchOption.AllDirectories).Length == 1 && File.Exists(Path.Combine(Root, "Directory.Packages.props")), "Expected exactly one root central package file.");
        Require(solution.Descendants("Folder").Single(folder => (string)folder.Attribute("Name") == "/00.SolutionItems/").Elements("File").Any(item => (string)item.Attribute("Path") == "Directory.Packages.props"), "CPM is missing from solution items.");
        foreach (var relative in projects)
        {
            var path = Path.Combine(Root, relative);
            var project = XmlFile(path);
            Require(!project.Descendants("PackageReference").Any(reference => reference.Attribute("Version") != null || reference.Attribute("VersionOverride") != null || reference.Element("Version") != null || reference.Element("VersionOverride") != null), "Per-project package versions: " + relative);
            foreach (var property in new[] { "IsPackable", "GeneratePackageOnBuild" })
                Require(project.Descendants(property).Count() == 1 && project.Descendants(property).Single().Value == "false", "Generated application must disable " + property + ": " + relative);
            foreach (var reference in project.Descendants("ProjectReference"))
            {
                var target = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path), ((string)reference.Attribute("Include")).Replace('\\', Path.DirectorySeparatorChar)));
                Require(target.StartsWith(Root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) && File.Exists(target), "Missing or external generated project reference: " + target);
            }
        }
        Require(Directory.Exists(Path.Combine(Root, Application + ".AppHost")) == Aspire && File.Exists(Path.Combine(Root, "aspire.config.json")) == Aspire, "Incorrect Aspire file selection.");
        Require(Directory.Exists(Path.Combine(Root, Application + ".CodeGenerator")) == Generator, "Incorrect code-generator selection.");
        foreach (var file in new[] { "build/_include.sh", "build/start.sh", "build/clean.sh", "build/.gitattributes" })
            Require(File.Exists(Path.Combine(Root, file)), "Missing generated API build helper: " + file);
        foreach (var file in new[] { "build/generate-code.sh", "build/replace-ts-variables.js" })
            Require(File.Exists(Path.Combine(Root, file)) == Generator, "Incorrect code-generator helper selection: " + file);
        Require(!File.Exists(Path.Combine(Root, "build/client-path.txt")), "Client paths must be rendered directly, without an extra file.");
        foreach (var script in Directory.GetFiles(Path.Combine(Root, "build"), "*.sh"))
            Require(!File.ReadAllText(script).Contains("\r"), "Generated Bash scripts must use LF line endings.");
        if (Generator)
        {
            var proxies = Member(Json(File.ReadAllText(Path.Combine(Root, Application + ".CodeGenerator/appsettings.json"))), "proxiesGenerator");
            var clientPath = string.IsNullOrWhiteSpace(ClientPath) ? "src/client" : ClientPath.Trim().Replace('\\', '/');
            var prefix = "../../../" + clientPath + "/src/app/services/http/clients/";
            Require(Value(proxies, "outputFile") == prefix + "api-proxies-angular.ts", "Incorrect direct proxy output path.");
            Require(!proxies.Elements().Any(element => JsonName(element) == "clientPathFile"), "Unexpected proxy configuration property.");
            var clientSettings = Member(proxies, "typeScriptClient");
            Require(Value(clientSettings, "clientBaseClass") == "BaseClient" && bool.Parse(Value(clientSettings, "useGetBaseUrlMethod")), "Base-client defaults changed.");
            Require(Value(Member(clientSettings, "typeScriptGeneratorSettings"), "extensionCode") == prefix + "base-client.ts", "Incorrect direct extension path.");
            var application = File.ReadAllText(Path.Combine(Root, Application + ".CodeGenerator/Application.cs"));
            var activeProxy = Regex.IsMatch(application, @"(?m)^\s*await _serviceProvider\.GetRequiredService<ProxiesGenerator>");
            Require(activeProxy == (Docs && !string.IsNullOrEmpty(ClientPath)), "Incorrect proxy opt-in selection.");
        }
        var adapter = Database == "sqlserver" ? "SqlServer" : Database == "postgresql" ? "PostgreSql" : Database == "mysql" ? "MySql" : Database == "oracle" ? "Oracle" : null;
        Require(adapter != null, "Unsupported database engine.");
        if (Generator)
        {
            var mapper = Path.Combine(Root, Application + ".CodeGenerator/Generators/StoredProcedureMapperGenerator.cs");
            Require(File.Exists(mapper) && File.ReadAllText(mapper).Contains("DatabaseProvider = \"" + adapter + "\";"), "Missing or incorrect provider-specific mapper generator.");
        }
        var data = XmlFile(Path.Combine(Root, Application + ".Data/" + Application + ".Data.csproj")).Descendants("PackageReference").ToArray();
        Require(data.Length == 1 && (string)data[0].Attribute("Include") == "Paradigm.Enterprise.Data." + adapter, "Incorrect Data adapter.");
        var api = XmlFile(Path.Combine(Root, Application + ".WebApi/" + Application + ".WebApi.csproj"));
        Require(api.Descendants("PackageReference").Any(reference => (string)reference.Attribute("Include") == "Scalar.AspNetCore") == Docs, "Incorrect documentation package selection.");
        Require(api.Descendants("PackageReference").Any(reference => (string)reference.Attribute("Include") == "Microsoft.ApplicationInsights.AspNetCore") == Insights, "Incorrect telemetry package selection.");
        var launch = JsonFile(Path.Combine(Root, Application + ".WebApi/Properties/launchSettings.json"));
        Require(bool.Parse(Value(Member(Member(launch, "profiles"), "https"), "launchBrowser")) == Docs, "Incorrect documentation browser launch selection.");
        if (Database != "sqlserver")
            foreach (var relative in new[] { ".AppHost/Extensions/SqlServerBuilderExtensions.cs", ".WebApi/Exceptions/Handlers/ForeignKeyExceptionMatcher.cs", ".WebApi/Exceptions/Handlers/UniqueKeyExceptionMatcher.cs" })
                Require(!File.Exists(Path.Combine(Root, Application + relative)), "SQL Server-only sample leaked into " + Database + ".");
        if (Aspire)
        {
            var path = Application + ".AppHost/" + Application + ".AppHost.csproj";
            var appHostProject = XmlFile(Path.Combine(Root, path));
            Require((string)appHostProject.Root.Attribute("Sdk") == "Microsoft.NET.Sdk", "AppHost must use the Aspire 17 project model.");
            foreach (var package in new[] { "Aspire.Hosting.AppHost", "Aspire.Hosting.Dotnet" })
                Require(appHostProject.Descendants("PackageReference").Any(item => (string)item.Attribute("Include") == package), "Missing Aspire 17 package: " + package);
            var appHostSource = File.ReadAllText(Path.Combine(Root, Application + ".AppHost/AppHost.cs"));
            Require(appHostSource.Contains("AddDotnetProject(\"api\", \"../" + Application + ".WebApi/" + Application + ".WebApi.csproj\""), "AppHost must register the API by its actual project path.");
            Require(!appHostSource.Contains("AddProject<"), "AppHost still uses obsolete project registration.");
            Require(solution.Descendants("Folder").Single(folder => (string)folder.Attribute("Name") == "/03.Hosts/").Elements("Project").Any(project => (string)project.Attribute("Path") == path), "AppHost is missing from 03.Hosts.");
            var host = XmlFile(Path.Combine(Root, path));
            var references = host.Descendants("ProjectReference").ToArray();
            Require(references.Length == 1 && (string)references[0].Attribute("Include") == "../" + Application + ".WebApi/" + Application + ".WebApi.csproj", "AppHost must reference exactly the generated API.");
            Require(Value(Member(JsonFile(Path.Combine(Root, "aspire.config.json")), "appHost"), "path") == path, "Incorrect Aspire configuration path.");
            var secrets = host.Descendants("UserSecretsId").Single().Value;
            Require(secrets != XmlFile(Path.Combine(SourceRoot, sourceName + ".AppHost/" + sourceName + ".AppHost.csproj")).Descendants("UserSecretsId").Single().Value && !secrets.Contains(Member(metadata, "guids").Elements().First().Value), "AppHost user-secrets ID was not regenerated.");
        }
        Pass("generated " + Database + " solution, selected files/packages, references, and host metadata");
    }

    private void CheckRestored()
    {
        var feed = Input("FRAMEWORK_PACKAGES");
        var cache = Input("PACKAGE_CACHE");
        var checkedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var project in ProjectPaths())
        {
            var assets = JsonFile(Path.Combine(Root, Path.GetDirectoryName(project), "obj/project.assets.json"));
            Require(Value(Member(Member(assets, "project"), "restore"), "centralPackageVersionsManagementEnabled") == "true", "CPM was not discovered: " + project);
            foreach (var library in Member(assets, "libraries").Elements().Where(library => Value(library, "type") == "package"))
            {
                var parts = JsonName(library).Split('/');
                if (!parts[0].StartsWith("Paradigm.Enterprise.", StringComparison.OrdinalIgnoreCase)) continue;
                Require(parts.Length == 2 && parts[1] == Version, "Unexpected framework version: " + JsonName(library));
                if (!checkedIds.Add(parts[0])) continue;
                var name = parts[0] + "." + parts[1] + ".nupkg";
                var local = Directory.GetFiles(feed, "*.nupkg").Where(path => Path.GetFileName(path).Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
                Require(local.Length == 1, "Expected one local framework package: " + name);
                Require(HashFile(local[0]) == HashFile(Path.Combine(cache, parts[0].ToLowerInvariant(), parts[1].ToLowerInvariant(), name.ToLowerInvariant())), "Restored package does not match the checkout's local package: " + name);
            }
        }
        Require(checkedIds.Count > 0, "No exact local framework packages were validated.");
        Pass("CPM and " + checkedIds.Count + " exact local framework package hashes");
    }

    private void CheckNoPackages()
    {
        Require(!Directory.GetFiles(Root, "*", SearchOption.AllDirectories).Any(path => new[] { ".nupkg", ".snupkg" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)), "Application projects emitted NuGet packages.");
        Pass("application build/pack emits no NuGet packages");
    }

    private static Process StartHost(string directory, string assembly, IEnumerable<string> arguments, IDictionary<string, string> environment)
    {
        var info = new ProcessStartInfo("dotnet") { WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        // RoslynCodeTaskFactory references netstandard2.0; the executing SDK supplies ArgumentList.
        var list = (IList<string>)typeof(ProcessStartInfo).GetProperty("ArgumentList").GetValue(info);
        list.Add(assembly);
        foreach (var argument in arguments) list.Add(argument);
        foreach (var pair in environment) info.EnvironmentVariables[pair.Key] = pair.Value;
        var process = new Process { StartInfo = info };
        try { process.Start(); return process; } catch { process.Dispose(); throw; }
    }

    private static void StopHost(Process process)
    {
        if (!process.HasExited)
        {
            try { typeof(Process).GetMethod("Kill", new[] { typeof(bool) }).Invoke(process, new object[] { true }); }
            catch (System.Reflection.TargetInvocationException) { if (!process.HasExited) throw; }
        }
        Require(process.WaitForExit(5000), "Test host did not stop.");
    }

    private static Tuple<int, string, string> Get(HttpClient client, string uri, int timeout = 5000)
    {
        using (var cancellation = new CancellationTokenSource(timeout))
        using (var response = client.GetAsync(uri, cancellation.Token).GetAwaiter().GetResult())
            return Tuple.Create((int)response.StatusCode, response.Content.ReadAsStringAsync().GetAwaiter().GetResult(), response.Content.Headers.ContentType == null ? "" : response.Content.Headers.ContentType.MediaType);
    }

    private void TestHost()
    {
        var directory = Path.Combine(Root, Application + ".WebApi");
        var assembly = Path.Combine(directory, "bin/Release/net10.0/" + Application + ".WebApi.dll");
        foreach (var mode in new[] { "Development", "Production" })
        {
            var reservation = new TcpListener(IPAddress.Loopback, 0);
            reservation.Start();
            var port = ((IPEndPoint)reservation.LocalEndpoint).Port;
            reservation.Stop();
            var address = "http://127.0.0.1:" + port;
            using (var process = StartHost(directory, assembly, new string[0], new Dictionary<string, string>
            {
                ["ASPNETCORE_URLS"] = address, ["ASPNETCORE_ENVIRONMENT"] = mode, ["DOTNET_ENVIRONMENT"] = mode,
                ["ConnectionStrings__SampleConnection"] = "Server=127.0.0.1,1;Database=TemplateValidation;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=1"
            }))
            using (var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                try
                {
                    var deadline = DateTime.UtcNow.AddSeconds(30);
                    var ready = false;
                    while (DateTime.UtcNow < deadline)
                    {
                        Require(!process.HasExited, "API exited before becoming ready.");
                        try { Get(client, address + "/", 2000); ready = true; break; }
                        catch (HttpRequestException) { Thread.Sleep(250); }
                        catch (System.Threading.Tasks.TaskCanceledException) { Thread.Sleep(250); }
                    }
                    Require(ready, "API did not start within 30 seconds.");
                    if (mode == "Development" && Docs)
                    {
                        var document = Get(client, address + "/openapi/v1.json");
                        var swagger = Get(client, address + "/swagger/v1/swagger.json");
                        Require(document.Item1 == 200 && document.Item3 == "application/json" && Value(Member(Json(document.Item2), "info"), "title") == Application + " API", "OpenAPI response failed.");
                        Require(swagger.Item1 == 200 && swagger.Item2 == document.Item2, "Swagger and OpenAPI responses differ.");
                        var scalar = Get(client, address + "/scalar/v1");
                        Require(scalar.Item1 == 200 && scalar.Item2.Contains("scalar") && Regex.IsMatch(scalar.Item2, "\"url\":\\s*\"/?openapi/(v1|\\{documentName\\})\\.json\""), "Scalar page/configuration failed.");
                        Require(Get(client, address + "/swagger/index.html").Item1 == 404, "Legacy Swagger UI remains active.");
                    }
                    else
                        foreach (var route in new[] { "/scalar", "/scalar/v1", "/openapi/v1.json", "/swagger/v1/swagger.json", "/swagger/index.html" })
                            Require(Get(client, address + route).Item1 == 404, "Documentation is exposed when disabled: " + mode + " " + route);
                    Pass(mode + " API documentation routes (enabled=" + (mode == "Development" && Docs) + ")");
                }
                catch
                {
                    StopHost(process);
                    Log.LogMessage(MessageImportance.High, output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult());
                    throw;
                }
                finally { StopHost(process); }
            }
        }
    }

    private void TestAppHost()
    {
        var directory = Path.Combine(Root, Application + ".AppHost");
        var assembly = Path.Combine(directory, "bin/Release/net10.0/" + Application + ".AppHost.dll");
        var manifest = Path.Combine(Root, "apphost-manifest.json");
        if (File.Exists(manifest)) File.Delete(manifest);
        var password = "TemplateValidation-" + Guid.NewGuid().ToString("N") + "!9";
        using (var process = StartHost(directory, assembly, new[] { "--publisher", "manifest", "--output-path", manifest }, new Dictionary<string, string> { ["Database__Password"] = password }))
        {
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            try
            {
                Require(process.WaitForExit(30000), "AppHost manifest export timed out.");
                Require(process.ExitCode == 0 && File.Exists(manifest), "Manifest export failed: " + output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult());
                var text = File.ReadAllText(manifest);
                Require(!text.Contains(password), "Manifest contains a plaintext password.");
                var resources = Member(Json(text), "resources");
                var projects = resources.Elements().Where(resource => Value(resource, "type") == "project.v0").ToArray();
                Require(projects.Length == 1 && JsonName(projects[0]) == "api", "AppHost must publish exactly one API.");
                var environment = Member(Member(resources, "api"), "env");
                Require(environment.Elements().Single(value => JsonName(value).Equals("ConnectionStrings__SampleConnection", StringComparison.OrdinalIgnoreCase)).Value == "{sampleconnection.connectionString}", "Incorrect SampleConnection injection.");
                var server = Database == "postgresql" ? "postgres" : Database;
                Require(Value(Member(resources, server), "type") == "container.v0", "Selected managed database is missing.");
                foreach (var optional in new[] { "client", "database-explorer", "storage-explorer", "e2e-tests", "database-bootstrap" })
                    Require(!resources.Elements().Any(resource => JsonName(resource).Equals(optional, StringComparison.OrdinalIgnoreCase)), "Optional resource remains enabled: " + optional);
                foreach (var feature in new[] { Tuple.Create("redis", "RedisCacheConnection", Redis), Tuple.Create("storage", "BlobStorageConnection", Storage) })
                {
                    Require(resources.Elements().Any(resource => JsonName(resource).Equals(feature.Item1, StringComparison.OrdinalIgnoreCase)) == feature.Item3, "Incorrect resource selection: " + feature.Item1);
                    Require(environment.Elements().Any(value => JsonName(value).Equals("ConnectionStrings__" + feature.Item2, StringComparison.OrdinalIgnoreCase)) == feature.Item3, "Incorrect feature connection: " + feature.Item2);
                }
                Pass(Database + " manifest, one API, connection injection, Redis=" + Redis + ", storage=" + Storage + ", no plaintext password");
            }
            finally { StopHost(process); }
        }
    }

    private void PackageVariant()
    {
        var version = Input("VARIANT_VERSION");
        var marker = Input("MARKER");
        Require(Regex.IsMatch(version, @"\A[0-9]+\.[0-9]+\.[0-9]+-installation\.[12]\z"), "Unexpected installation fixture version.");
        var releasePath = Path.Combine(Root, "build/Paradigm.Version.props");
        var release = XmlFile(releasePath);
        release.Descendants("ParadigmEnterpriseVersion").Single().Value = version;
        release.Save(releasePath);
        var destination = Path.Combine(Root, "templates/web-api/artifacts/packages/Paradigm.Enterprise.Templates.WebApi." + version + ".nupkg");
        Require(Path.GetFullPath(destination) != Package, "Cannot overwrite the source package.");
        File.Copy(Package, destination, true);
        using (var file = File.Open(destination, FileMode.Open, FileAccess.ReadWrite))
        using (var archive = new ZipArchive(file, ZipArchiveMode.Update))
        {
            var entry = archive.Entries.Single(candidate => candidate.FullName.EndsWith(".nuspec"));
            var spec = XmlText(EntryText(archive, entry.FullName));
            Require(spec.Descendants().Single(element => element.Name.LocalName == "id").Value == "Paradigm.Enterprise.Templates.WebApi", "Incorrect source package ID.");
            spec.Descendants().Single(element => element.Name.LocalName == "version").Value = version;
            var name = entry.FullName;
            entry.Delete();
            using (var stream = archive.CreateEntry(name).Open()) spec.Save(stream);
            var existing = archive.GetEntry("content/installation-test.txt");
            if (existing != null) existing.Delete();
            using (var writer = new StreamWriter(archive.CreateEntry("content/installation-test.txt").Open(), new UTF8Encoding(false))) writer.Write(marker);
        }
    }

    private void TestInventory()
    {
        var metadata = Path.Combine(Root, ".template.config");
        Directory.CreateDirectory(metadata);
        foreach (var name in new[] { "template.json", "icon.png" }) File.Copy(Path.Combine(SourceRoot, ".template.config", name), Path.Combine(metadata, name));
        File.SetAttributes(metadata, File.GetAttributes(metadata) | FileAttributes.Hidden);
        File.WriteAllText(Path.Combine(Root, "Program.cs"), "// fixture");
        foreach (var relative in new[] { "bin/ignored.cs", "obj/ignored.cs", ".vs/ignored", "project.user", "project.suo" })
        {
            var path = Path.Combine(Root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "excluded");
        }
        Require(SourceFiles(Root).Select(path => Relative(Root, path)).OrderBy(path => path).SequenceEqual(new[] { ".template.config/icon.png", ".template.config/template.json", "Program.cs" }.OrderBy(path => path)), "Hidden metadata/source inventory failed.");
        Pass("hidden template metadata retained and build/IDE artifacts excluded");
    }

    #endregion
}
