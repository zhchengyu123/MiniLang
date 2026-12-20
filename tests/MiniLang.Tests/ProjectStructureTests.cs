using System.IO;
using System.Xml.Linq;
using Xunit;

namespace MiniLang.Tests;

public sealed class ProjectStructureTests
{
    private static readonly IReadOnlyDictionary<string, string[]>
        ExpectedReferences = new Dictionary<string, string[]>(
            StringComparer.Ordinal)
        {
            ["MiniLang.Numerics"] = [],
            ["MiniLang.Core"] = ["MiniLang.Numerics"],
            ["MiniLang.Compiler"] = ["MiniLang.Core", "MiniLang.Numerics"],
            ["MiniLang.Vm"] = ["MiniLang.Core", "MiniLang.Numerics"],
            ["MiniLang.Assembler"] = ["MiniLang.Core", "MiniLang.Numerics"],
            ["MiniLang.Disassembler"] = ["MiniLang.Core", "MiniLang.Numerics"],
            ["MiniLang.Cli"] =
            [
                "MiniLang.Core",
                "MiniLang.Numerics",
                "MiniLang.Compiler",
                "MiniLang.Vm",
                "MiniLang.Assembler",
                "MiniLang.Disassembler"
            ],
            ["MiniLang.Tests"] =
            [
                "MiniLang.Numerics",
                "MiniLang.Core",
                "MiniLang.Compiler",
                "MiniLang.Vm",
                "MiniLang.Assembler",
                "MiniLang.Disassembler",
                "MiniLang.Cli"
            ]
        };

    [Fact]
    public void Projects_HaveExpectedDependencyDirection()
    {
        string root = FindRepositoryRoot();

        foreach ((string projectName, string[] expected) in
                 ExpectedReferences)
        {
            string projectPath = projectName == "MiniLang.Tests"
                ? Path.Combine(
                    root,
                    "tests",
                    projectName,
                    projectName + ".csproj")
                : Path.Combine(
                    root,
                    "src",
                    projectName,
                    projectName + ".csproj");

            Assert.True(
                File.Exists(projectPath),
                "缺少项目文件：" + projectPath);

            XDocument document = XDocument.Load(projectPath);
            string[] actual = document
                .Descendants("ProjectReference")
                .Select(element =>
                    element.Attribute("Include")?.Value)
                .Where(include => !string.IsNullOrEmpty(include))
                .Select(include =>
                    Path.GetFileNameWithoutExtension(
                        include!
                            .Replace(
                                '\\',
                                Path.DirectorySeparatorChar)
                            .Replace(
                                '/',
                                Path.DirectorySeparatorChar)))
                .OrderBy(
                    name => name,
                    StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(
                expected
                    .OrderBy(
                        name => name,
                        StringComparer.Ordinal)
                    .ToArray(),
                actual);
        }
    }

    [Fact]
    public void CliProject_ProducesMinilangExecutable()
    {
        string root = FindRepositoryRoot();
        string projectPath = Path.Combine(
            root,
            "src",
            "MiniLang.Cli",
            "MiniLang.Cli.csproj");
        XDocument document = XDocument.Load(projectPath);

        Assert.Equal(
            "minilang",
            document.Descendants("AssemblyName")
                .Single()
                .Value);
        Assert.Equal(
            "Exe",
            document.Descendants("OutputType")
                .Single()
                .Value);
    }

    [Fact]
    public void DirectoryBuildProps_SetsSharedBuildSettings()
    {
        string root = FindRepositoryRoot();
        XDocument document = XDocument.Load(
            Path.Combine(root, "Directory.Build.props"));

        Assert.Equal(
            "net10.0",
            Setting(document, "TargetFramework"));
        Assert.Equal(
            "enable",
            Setting(document, "Nullable"));
        Assert.Equal(
            "enable",
            Setting(document, "ImplicitUsings"));
        Assert.Equal(
            "latest",
            Setting(document, "LangVersion"));
        Assert.Equal(
            "true",
            Setting(document, "Deterministic"));
    }

    private static string Setting(
        XDocument document,
        string name)
    {
        return document.Descendants(name)
            .Single()
            .Value;
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory =
            new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(
                    directory.FullName,
                    "MiniLang.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException(
            "找不到包含 MiniLang.slnx 的仓库根目录。");
    }
}
