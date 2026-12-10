using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;

namespace Paradigm.Enterprise.Cli.Tests;

[TestClass]
[DoNotParallelize]
public sealed class TemplateClientGenerationTests
{
    #region Public Methods

    [TestMethod]
    public async Task Configured_client_generation_uses_direct_paths_and_the_existing_base_client()
    {
        var temporary = Path.Combine(Path.GetTempPath(), $"paradigm-client-generation-{Guid.NewGuid():N}");
        var listener = new TcpListener(IPAddress.Loopback, 0);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var server = ServeDocumentAsync(listener, cancellation.Token);
            var generate = CreateGenerator(temporary, "src/client with spaces", null, $"http://127.0.0.1:{port}/openapi.json");
            await generate().WaitAsync(cancellation.Token);
            await server;
            var output = Path.Combine(temporary, "src/client with spaces/src/app/services/http/clients/api-proxies-angular.ts");
            var source = File.ReadAllText(output);
            StringAssert.Contains(source, "WidgetsClient");
            StringAssert.Contains(source, "interface Widget");
            StringAssert.Contains(source, "export class BaseClient");
            StringAssert.Contains(source, "extends BaseClient");
            StringAssert.Contains(source, "this.getBaseUrl(");
            Assert.IsFalse(File.Exists(Path.Combine(temporary, "src/api/build/client-path.txt")));
        }
        finally
        {
            cancellation.Cancel();
            listener.Stop();
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(" ")]
    public async Task Missing_proxy_output_fails_before_generating(string output)
    {
        var temporary = Path.Combine(Path.GetTempPath(), $"paradigm-client-path-{Guid.NewGuid():N}");
        try
        {
            var generate = CreateGenerator(temporary, "src/client", output, "http://127.0.0.1:1/unavailable");
            await Assert.ThrowsAsync<ArgumentException>(generate);
        }
        finally
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }
    }

    [TestMethod]
    public async Task Missing_default_client_extension_fails_before_writing_proxies()
    {
        var temporary = Path.Combine(Path.GetTempPath(), $"paradigm-client-extension-{Guid.NewGuid():N}");
        try
        {
            var generate = CreateGenerator(temporary, "src/client", null, "http://127.0.0.1:1/unavailable", includeExtension: false);
            await Assert.ThrowsAsync<FileNotFoundException>(generate);
            Assert.IsFalse(File.Exists(Path.Combine(temporary, "src/client/src/app/services/http/clients/api-proxies-angular.ts")));
        }
        finally
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }
    }

    #endregion

    #region Private Methods

    private static Func<Task> CreateGenerator(string repository, string clientPath, string? output, string url, bool includeExtension = true)
    {
        var root = FindRepositoryRoot();
        var reference = MapperGenerationAssertions.FixtureAssembly(root);
        var source = File.ReadAllText(Path.Combine(root, "templates/web-api/src/Paradigm.Web.ApiTemplate.CodeGenerator/Generators/ProxiesGenerator.cs"));
        var assembly = MapperGenerationAssertions.WriteFixture(reference, Path.Combine(repository, "generator"), source);
        var type = Assembly.LoadFrom(assembly).GetType("Paradigm.Web.ApiTemplate.CodeGenerator.Generators.ProxiesGenerator", throwOnError: true)!;
        var settings = new ConfigurationBuilder().AddJsonFile(Path.Combine(root, "templates/web-api/src/Paradigm.Web.ApiTemplate.CodeGenerator/appsettings.json")).Build();
        var values = settings.AsEnumerable().ToDictionary(pair => pair.Key, pair => pair.Value);
        var generatorDirectory = Path.Combine(repository, "src/api/Fixture.CodeGenerator");
        Directory.CreateDirectory(generatorDirectory);
        const string extensionKey = "proxiesGenerator:typeScriptClient:typeScriptGeneratorSettings:extensionCode";
        values[extensionKey] = values[extensionKey]!.Replace("__CLIENT_PATH_JSON__", clientPath);
        var extension = Path.GetFullPath(Path.Combine(generatorDirectory, values[extensionKey]!));
        Directory.CreateDirectory(Path.GetDirectoryName(extension)!);
        if (includeExtension)
            File.WriteAllText(extension, "export class BaseClient { protected getBaseUrl(defaultUrl: string, baseUrl?: string): string { return baseUrl ?? defaultUrl; } }");
        values["proxiesGenerator:outputFile"] = output ?? values["proxiesGenerator:outputFile"]!.Replace("__CLIENT_PATH_JSON__", clientPath);
        values["proxiesGenerator:swaggerUrl"] = url;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var logger = typeof(NullLogger<>).MakeGenericType(type).GetField("Instance")!.GetValue(null);
        var generator = Activator.CreateInstance(type, configuration, logger);
        return async () =>
        {
            var previousDirectory = Directory.GetCurrentDirectory();
            try
            {
                Directory.SetCurrentDirectory(generatorDirectory);
                await (Task)type.GetMethod("GenerateCodeAsync")!.Invoke(generator, null)!;
            }
            finally
            {
                Directory.SetCurrentDirectory(previousDirectory);
            }
        };
    }

    private static async Task ServeDocumentAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        using var client = await listener.AcceptTcpClientAsync(cancellationToken);
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
        while (await reader.ReadLineAsync(cancellationToken) is { Length: > 0 }) { }
        var document = """
            {"openapi":"3.0.1","info":{"title":"Fixture API","version":"v1"},"paths":{"/widgets":{"get":{"tags":["Widgets"],"operationId":"GetAll","responses":{"200":{"description":"OK","content":{"application/json":{"schema":{"type":"array","items":{"$ref":"#/components/schemas/Widget"}}}}}}}}},"components":{"schemas":{"Widget":{"type":"object","required":["id"],"properties":{"id":{"type":"integer","format":"int32"},"name":{"type":"string"}}}}}}
            """;
        var body = Encoding.UTF8.GetBytes(document);
        var header = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(header, cancellationToken);
        await stream.WriteAsync(body, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private static string FindRepositoryRoot()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
            if (File.Exists(Path.Combine(current.FullName, "src/Paradigm.Enterprise.slnx"))) return current.FullName;
        throw new DirectoryNotFoundException("Repository root was not found.");
    }

    #endregion
}
