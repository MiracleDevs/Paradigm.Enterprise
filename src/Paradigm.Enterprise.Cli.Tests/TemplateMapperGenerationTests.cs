using System.Reflection;
using System.Data;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Paradigm.Enterprise.Cli.Tests;

[TestClass]
[DoNotParallelize]
public class TemplateMapperGenerationTests
{
    #region Public Methods

    [TestMethod]
    [DataRow("sqlserver", "")]
    [DataRow("postgresql", "PostgreSql")]
    [DataRow("mysql", "MySql")]
    [DataRow("oracle", "Oracle")]
    public async Task Template_mappers_compile_map_and_register_for_the_selected_engine(string provider, string symbol)
    {
        var fixture = MapperGenerationAssertions.FixtureAssembly(FindRepositoryRoot());
        var temporary = Path.Combine(Path.GetTempPath(), $"paradigm-template-mappers-{Guid.NewGuid():N}");
        var output = Path.Combine(temporary, "output");
        try
        {
            var generate = CreateGenerator(fixture, fixture, temporary, output, symbol);
            var registration = Path.Combine(output, "Mappers", "StoreProcedureMappersRegisterer.cs");
            Directory.CreateDirectory(Path.GetDirectoryName(registration)!);
            File.Copy(Path.Combine(FindRepositoryRoot(), "templates/web-api/src/Paradigm.Web.ApiTemplate.Data/Mappers/StoreProcedureMappersRegisterer.cs"), registration);
            generate();
            await MapperGenerationAssertions.AssertCompilesAndMapsAsync(fixture, output, provider);
            var snapshot = MapperGenerationAssertions.Snapshot(output);
            generate();
            MapperGenerationAssertions.AssertSameFiles(snapshot, output);

            var handwritten = Path.Combine(output, "Mappers", "StoreProcedureMappersRegisterer.cs");
            File.WriteAllText(handwritten, "// handwritten registration");
            var exception = Assert.Throws<TargetInvocationException>(generate);
            Assert.IsInstanceOfType<InvalidOperationException>(exception.InnerException);
            Assert.AreEqual("// handwritten registration", File.ReadAllText(handwritten));
        }
        finally
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }
    }

    [TestMethod]
    public void PostgreSql_array_readers_preserve_values_and_defaults()
    {
        var reference = MapperGenerationAssertions.FixtureAssembly(FindRepositoryRoot());
        var temporary = Path.Combine(Path.GetTempPath(), $"paradigm-template-arrays-{Guid.NewGuid():N}");
        try
        {
            var fixture = MapperGenerationAssertions.WriteFixture(reference, Path.Combine(temporary, "input"), """
                namespace FocusedFixture;
                public sealed class ArrayInput { public int[] Values { get; set; } = []; }
                public sealed class ArrayRow
                {
                    public int[] Values { get; set; } = [];
                    public string[] Labels { get; set; } = [];
                }
                public sealed class ArrayProcedure : Paradigm.Enterprise.Data.PostgreSql.StoredProcedures.ResultStoredProcedureBase<ArrayInput, System.Collections.Generic.List<ArrayRow>>
                {
                    protected override string StoredProcedureName => "ReadArrays";
                }
                """);
            var output = Path.Combine(temporary, "output");
            CreateGenerator(reference, fixture, temporary, output, "PostgreSql")();
            var generated = MapperGenerationAssertions.CompileGenerated(fixture, output);
            var mapper = Activator.CreateInstance(generated.GetType("MapperFixture.Data.Mappers.DataReaders.ArrayRowDataReaderMapper", throwOnError: true)!)!;
            using var table = new DataTable();
            table.Columns.Add("Values", typeof(int[]));
            table.Columns.Add("Labels", typeof(string[]));
            table.Rows.Add(new object[] { new[] { 3, 7 }, new[] { "first", "second" } });
            table.Rows.Add(DBNull.Value, DBNull.Value);
            using var reader = table.CreateDataReader();
            Assert.IsTrue(reader.Read());
            var mapped = mapper.GetType().GetMethod("Map")!.Invoke(mapper, [reader])!;
            CollectionAssert.AreEqual(new[] { 3, 7 }, (int[])mapped.GetType().GetProperty("Values")!.GetValue(mapped)!);
            CollectionAssert.AreEqual(new[] { "first", "second" }, (string[])mapped.GetType().GetProperty("Labels")!.GetValue(mapped)!);
            Assert.IsTrue(reader.Read());
            mapped = mapper.GetType().GetMethod("Map")!.Invoke(mapper, [reader])!;
            Assert.IsEmpty((int[])mapped.GetType().GetProperty("Values")!.GetValue(mapped)!);
            Assert.IsEmpty((string[])mapped.GetType().GetProperty("Labels")!.GetValue(mapped)!);
        }
        finally
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }
    }

    [TestMethod]
    public void Unsupported_template_parameters_fail_before_writing_any_mapper()
    {
        var reference = MapperGenerationAssertions.FixtureAssembly(FindRepositoryRoot());
        var temporary = Path.Combine(Path.GetTempPath(), $"paradigm-template-unsupported-{Guid.NewGuid():N}");
        try
        {
            var fixture = MapperGenerationAssertions.WriteFixture(reference, Path.Combine(temporary, "input"), """
                namespace FocusedFixture;
                public sealed class Input { public int[] Values { get; set; } = []; }
                public sealed class Unsupported : Paradigm.Enterprise.Data.MySql.StoredProcedures.StoredProcedureBase<Input>
                {
                    protected override string StoredProcedureName => "Unsupported";
                }
                """);
            var output = Path.Combine(temporary, "output");
            var generate = CreateGenerator(reference, fixture, temporary, output, "MySql");
            var exception = Assert.Throws<TargetInvocationException>(generate);
            Assert.IsInstanceOfType<NotSupportedException>(exception.InnerException);
            Assert.IsFalse(Directory.Exists(output));
        }
        finally
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }
    }

    #endregion

    #region Private Methods

    private static Action CreateGenerator(string reference, string fixture, string directory, string output, string symbol)
    {
        var path = Path.Combine(FindRepositoryRoot(), "templates/web-api/src/Paradigm.Web.ApiTemplate.CodeGenerator/Generators/StoredProcedureMapperGenerator.cs");
        var source = File.ReadAllText(path).Replace("Paradigm.Web.ApiTemplate", "MapperFixture", StringComparison.Ordinal);
        if (symbol.Length > 0) source = $"#define {symbol}\n" + source;
        var compiled = MapperGenerationAssertions.WriteFixture(reference, Path.Combine(directory, "generator"), source);
        var type = Assembly.LoadFrom(compiled).GetType("MapperFixture.CodeGenerator.Generators.StoredProcedureMapperGenerator", throwOnError: true)!;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["dataReaderMapperGenerator:outputPath"] = Path.Combine(output, "Mappers")
        }).Build();
        var logger = typeof(NullLogger<>).MakeGenericType(type).GetField("Instance")!.GetValue(null);
        var generator = Activator.CreateInstance(type, configuration, logger, Assembly.LoadFrom(fixture));
        return () => type.GetMethod("GenerateCode")!.Invoke(generator, null);
    }

    private static string FindRepositoryRoot()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
            if (File.Exists(Path.Combine(current.FullName, "src/Paradigm.Enterprise.slnx"))) return current.FullName;
        throw new DirectoryNotFoundException("Repository root was not found.");
    }

    #endregion
}
