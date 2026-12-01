using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

// Compiled by the SDK's RoslynCodeTaskFactory; no restore or additional packages.
public sealed class ParadigmReleaseMetadata : Task
{
    #region Properties

    [Required]
    public string RepositoryRoot { get; set; }

    [Required]
    public string Operation { get; set; }

    public string Version { get; set; }
    public string ExpectedVersion { get; set; }

    #endregion

    #region Overrides

    public override bool Execute()
    {
        try
        {
            RepositoryRoot = Path.GetFullPath(RepositoryRoot);
            var current = ReadVersion();
            switch (Operation)
            {
                case "UpdateTemplates":
                    var update = PlanTemplates(current, false);
                    if (update != null) File.WriteAllBytes(TemplatePath(), update);
                    break;
                case "CheckTemplates": PlanTemplates(current, true); break;
                case "SetVersion": SetVersion(current); current = Version; break;
                case "VerifyVersion": VerifyVersion(current); break;
                default: throw new InvalidOperationException("Unknown release operation: " + Operation);
            }
            Log.LogMessage(MessageImportance.High, "Release and template metadata checked: " + current + ".");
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

    private string FilePath(string relative) => Path.Combine(RepositoryRoot, relative.Replace('/', Path.DirectorySeparatorChar));
    private string TemplatePath() => FilePath("templates/web-api/src/Directory.Packages.props");

    private static XDocument ReadXml(string path)
    {
        using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static XElement[] Properties(XDocument document, string name) => document.Root.Elements()
        .Where(group => group.Name.LocalName == "PropertyGroup")
        .SelectMany(group => group.Elements().Where(element => element.Name.LocalName == name)).ToArray();

    private static XElement OneProperty(XDocument document, string name, string description)
    {
        var matches = Properties(document, name);
        if (matches.Length != 1 || string.IsNullOrWhiteSpace(matches[0].Value))
            throw new InvalidOperationException("Expected one " + name + " in " + description + ".");
        return matches[0];
    }

    private string ReadVersion()
    {
        var version = OneProperty(ReadXml(FilePath("build/Paradigm.Version.props")), "ParadigmEnterpriseVersion", "build/Paradigm.Version.props").Value;
        ValidateVersion(version);
        return version;
    }

    private static void ValidateVersion(string version)
    {
        if (version == null || !Regex.IsMatch(version, @"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?\z"))
            throw new InvalidOperationException("Release version must be major.minor.patch with an optional SemVer prerelease suffix.");
        var separator = version.IndexOf('-');
        if (separator >= 0 && version.Substring(separator + 1).Split('.').Any(identifier => Regex.IsMatch(identifier, @"\A0[0-9]+\z")))
            throw new InvalidOperationException("Numeric prerelease identifiers cannot have leading zeroes.");
    }

    private static bool Conditional(XElement element) => element.Attribute("Condition") != null || element.Parent.Attribute("Condition") != null;

    private static Dictionary<string, XElement> CentralEntries(XDocument document, string description)
    {
        var entries = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in document.Root.Elements().Where(group => group.Name.LocalName == "ItemGroup")
            .SelectMany(group => group.Elements().Where(element => element.Name.LocalName == "PackageVersion")))
        {
            var id = (string)entry.Attribute("Include");
            if (string.IsNullOrWhiteSpace(id) || entries.ContainsKey(id))
                throw new InvalidOperationException(description + " must declare each PackageVersion Include exactly once: '" + id + "'.");
            entries.Add(id, entry);
        }
        return entries;
    }

    private static IEnumerable<string> SourceFiles(string directory, string pattern) => Directory.GetFiles(directory, pattern, SearchOption.AllDirectories)
        .Where(path => !path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(segment => segment.Equals("bin", StringComparison.OrdinalIgnoreCase) || segment.Equals("obj", StringComparison.OrdinalIgnoreCase)));

    private byte[] PlanTemplates(string version, bool check)
    {
        var path = TemplatePath();
        var root = Path.GetDirectoryName(path);
        var central = ReadXml(path);
        var enabled = OneProperty(central, "ManagePackageVersionsCentrally", "template CPM");
        var templateVersion = OneProperty(central, "ParadigmEnterpriseVersion", "template CPM");
        if (enabled.Value != "true") throw new InvalidOperationException("Template CPM must enable ManagePackageVersionsCentrally.");
        var entries = CentralEntries(central, "Template CPM");
        var shared = CentralEntries(ReadXml(FilePath("src/Directory.Packages.props")), "Framework CPM");
        var projects = SourceFiles(root, "*.csproj").ToArray();
        if (projects.Length == 0) throw new InvalidOperationException("No template projects found.");
        if (SourceFiles(root, "Directory.Packages.props").Count() != 1)
            throw new InvalidOperationException("The template must have exactly one solution-root Directory.Packages.props.");
        foreach (var project in projects)
        {
            var document = ReadXml(project);
            foreach (var propertyName in new[] { "IsPackable", "GeneratePackageOnBuild" })
            {
                var property = OneProperty(document, propertyName, project);
                if (property.Value != "false" || Conditional(property))
                    throw new InvalidOperationException("Template application projects must disable NuGet packaging: " + project + " must declare unconditional " + propertyName + "=false.");
            }
            foreach (var reference in document.Descendants().Where(element => element.Name.LocalName == "PackageReference"))
            {
                var id = (string)reference.Attribute("Include") ?? "";
                if (reference.Attribute("Version") != null || reference.Attribute("VersionOverride") != null ||
                    reference.Elements().Any(element => element.Name.LocalName == "Version" || element.Name.LocalName == "VersionOverride"))
                    throw new InvalidOperationException("Template package references must be versionless: " + project + ", " + id + ".");
                if (!entries.ContainsKey(id)) throw new InvalidOperationException("Template CPM is missing a central version for '" + id + "'.");
            }
        }
        var changes = new List<string>();
        if (templateVersion.Value != version)
        {
            changes.Add("ParadigmEnterpriseVersion: " + templateVersion.Value + " -> " + version);
            templateVersion.Value = version;
        }
        foreach (var pair in entries)
        {
            if (Conditional(pair.Value)) throw new InvalidOperationException("Template central versions must be unconditional: " + pair.Key + ".");
            string expected = null;
            if (pair.Key.StartsWith("Paradigm.Enterprise.", StringComparison.OrdinalIgnoreCase)) expected = "$(ParadigmEnterpriseVersion)";
            else if (shared.ContainsKey(pair.Key))
            {
                var source = shared[pair.Key];
                expected = (string)source.Attribute("Version");
                if (Conditional(source) || string.IsNullOrWhiteSpace(expected) || expected.Contains("$("))
                    throw new InvalidOperationException("Shared package '" + pair.Key + "' needs an unconditional, literal framework version before it can be synchronized.");
            }
            if (expected != null && (string)pair.Value.Attribute("Version") != expected)
            {
                changes.Add(pair.Key + ": " + (string)pair.Value.Attribute("Version") + " -> " + expected);
                pair.Value.SetAttributeValue("Version", expected);
            }
        }
        if (check && changes.Count != 0)
            throw new InvalidOperationException("Template version drift. Run bash build/templates/update-templates.sh.\n" + string.Join("\n", changes));
        if (changes.Count == 0) return null;
        foreach (var change in changes) Log.LogMessage(MessageImportance.High, change);
        var original = File.ReadAllText(path);
        var text = central.ToString(SaveOptions.DisableFormatting);
        if (central.Declaration != null) text = central.Declaration + "\n" + text;
        if (original.Contains("\r\n")) text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        return EncodeLike(path, text);
    }

    private static byte[] EncodeLike(string path, string text)
    {
        var original = File.ReadAllBytes(path);
        var body = new UTF8Encoding(false).GetBytes(text);
        return original.Length >= 3 && original[0] == 239 && original[1] == 187 && original[2] == 191
            ? new byte[] { 239, 187, 191 }.Concat(body).ToArray() : body;
    }

    private void RequireChangelog(string version)
    {
        var heading = "Version `" + version + "`";
        if (!File.ReadLines(FilePath("CHANGELOG.md")).Contains(heading, StringComparer.Ordinal))
            throw new InvalidOperationException("Add the '" + heading + "' changelog entry and release notes before setting the release version.");
    }

    private string PluginVersion()
    {
        var serializer = new DataContractJsonSerializer(typeof(Dictionary<string, object>),
            new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });
        using (var stream = File.OpenRead(FilePath(".codex-plugin/plugin.json")))
        {
            var plugin = (Dictionary<string, object>)serializer.ReadObject(stream);
            object version;
            if (!plugin.TryGetValue("version", out version) || !(version is string))
                throw new InvalidOperationException("Expected one plugin version field.");
            return (string)version;
        }
    }

    private void VerifyProjects()
    {
        foreach (var project in SourceFiles(FilePath("src"), "*.csproj"))
            if (ReadXml(project).Descendants().Any(element => element.Name.LocalName == "Version"))
                throw new InvalidOperationException("Version drift: source project files must inherit ParadigmEnterpriseVersion and cannot declare Version: " + project);
        foreach (var project in SourceFiles(FilePath("example"), "*.csproj"))
            foreach (var reference in ReadXml(project).Descendants().Where(element => element.Name.LocalName == "PackageReference" &&
                ((string)element.Attribute("Include") ?? "").StartsWith("Paradigm.Enterprise.", StringComparison.Ordinal)))
                if ((string)reference.Attribute("Version") != "$(ParadigmEnterpriseVersion)")
                    throw new InvalidOperationException("Version drift: example Paradigm package references must use $(ParadigmEnterpriseVersion): " + project);
    }

    private void VerifyVersion(string version)
    {
        PlanTemplates(version, true);
        RequireChangelog(version);
        if (PluginVersion() != version) throw new InvalidOperationException("Version drift: plugin metadata must match " + version + ".");
        VerifyProjects();
    }

    private void SetVersion(string current)
    {
        ValidateVersion(Version);
        if (!string.IsNullOrEmpty(ExpectedVersion) && current != ExpectedVersion)
            throw new InvalidOperationException("Expected version '" + ExpectedVersion + "', found '" + current + "'.");
        RequireChangelog(Version);
        PluginVersion();
        VerifyProjects();
        var release = FilePath("build/Paradigm.Version.props");
        var plugin = FilePath(".codex-plugin/plugin.json");
        var releaseText = File.ReadAllText(release);
        var pluginText = File.ReadAllText(plugin);
        var releasePattern = @"(<ParadigmEnterpriseVersion>)[^<]+(</ParadigmEnterpriseVersion>)";
        var pluginPattern = "(?m)^(\\s*\"version\"\\s*:\\s*\")[^\"]+(\".*)$";
        if (Regex.Matches(releaseText, releasePattern).Count != 1 || Regex.Matches(pluginText, pluginPattern).Count != 1)
            throw new InvalidOperationException("Expected one release version property and one plugin version field.");
        var originals = new[] { release, plugin, TemplatePath() }.ToDictionary(path => path, File.ReadAllBytes);
        var template = PlanTemplates(Version, false);
        try
        {
            File.WriteAllBytes(release, EncodeLike(release, Regex.Replace(releaseText, releasePattern, match => match.Groups[1].Value + Version + match.Groups[2].Value)));
            File.WriteAllBytes(plugin, EncodeLike(plugin, Regex.Replace(pluginText, pluginPattern, match => match.Groups[1].Value + Version + match.Groups[2].Value)));
            if (template != null) File.WriteAllBytes(TemplatePath(), template);
            VerifyVersion(Version);
        }
        catch
        {
            foreach (var original in originals)
                if (!File.Exists(original.Key) || !File.ReadAllBytes(original.Key).SequenceEqual(original.Value))
                    File.WriteAllBytes(original.Key, original.Value);
            throw;
        }
        Log.LogMessage(MessageImportance.High, "Release metadata and templates updated from " + current + " to " + Version + ".");
    }

    #endregion
}
