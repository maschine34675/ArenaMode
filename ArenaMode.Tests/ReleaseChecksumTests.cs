using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ArenaMode.Tests;

/// <summary>
/// The checksum asset of a package (<c>ArenaMode-&lt;version&gt;.zip.sha256</c>): one line in the format GNU coreutils
/// writes and <c>sha256sum -c</c> reads as it is, the lower-case SHA-256, two spaces, the archive's file name and one
/// LF, in ASCII without a BOM. Up to 0.8.0 tools/Package-TestRelease.ps1 wrote it with Set-Content, which ends the
/// line with CRLF, and <c>sha256sum -c</c> then looks for a file whose name ends in a CR ("No such file").
///
/// The writer is lifted out of the real packaging script with its syntax tree (the script itself builds a whole
/// package); the check is imported from the real tools/Verify-TestRelease.py, which the packaging script runs on the
/// archive and its checksum asset before it reports a package ready.
/// </summary>
public sealed class ReleaseChecksumTests
{
    private const string ArchiveName = "ArenaMode-9.9.9.zip";

    /// <summary>The fragment of the verifier's refusal for every line that is not in the agreed format.</summary>
    private const string NotTheFormat = "exactly one line";

    private const string PowerShellRunner = """
        param([string]$ScriptPath, [string]$ArchivePath)
        Set-StrictMode -Version Latest
        $ErrorActionPreference = 'Stop'
        $errors = $null
        $tree = [System.Management.Automation.Language.Parser]::ParseFile($ScriptPath, [ref]$null, [ref]$errors)
        if ($errors.Count -gt 0) { throw "cannot parse $ScriptPath" }
        $definition = @($tree.FindAll({ $args[0] -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $args[0].Name -eq 'Write-ArenaPackageChecksum' }, $false))
        if ($definition.Count -ne 1) { throw "$ScriptPath needs exactly one function Write-ArenaPackageChecksum" }
        . ([scriptblock]::Create($definition[0].Extent.Text))
        Write-ArenaPackageChecksum $ArchivePath
        """;

    private const string PythonRunner = """
        import importlib.util, json, sys

        spec = importlib.util.spec_from_file_location('verify_test_release', sys.argv[1])
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        with open(sys.argv[2], encoding='utf-8') as handle:
            plan = json.load(handle)


        def report(name, action):
            try:
                action()
                print(name + '\tOK')
            except AssertionError as error:
                print(name + '\tFAIL\t' + str(error).replace('\n', ' '))


        for case in plan['lines']:
            with open(case['path'], 'rb') as line_file:
                data = line_file.read()
            report(case['name'], lambda: module.check_checksum_file(data, plan['archiveName'], plan['sha256']))
        for case in plan['files']:
            report(case['name'], lambda: module.verify_checksum(plan['archive'], case['path']))
        """;

    [SkippableFact]
    public void ThePackageScriptWritesTheChecksumAssetInSha256sumFormat()
    {
        SkipWithout("pwsh.exe", "-NoLogo", "-NoProfile", "-Command", "exit 0");
        string script = Path.Combine(RepoFiles.Root, "tools", "Package-TestRelease.ps1");
        Assert.True(File.Exists(script), "missing " + script);

        var directory = Directory.CreateTempSubdirectory("arena-release-checksum-");
        try
        {
            string archive = Path.Combine(directory.FullName, ArchiveName);
            File.WriteAllBytes(archive, ArchiveBytes());
            string runner = Path.Combine(directory.FullName, "runner.ps1");
            File.WriteAllText(runner, PowerShellRunner);

            Assert.True(ArenaWhitelistTests.TryRunProcess("pwsh.exe",
                new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", runner, script, archive },
                out string output, out string errors, out int exitCode), "pwsh.exe could not be started");
            Assert.True(exitCode == 0, "the lifted writer failed (" + exitCode.ToString(CultureInfo.InvariantCulture) + "):\n" + output + "\n" + errors);

            string expected = Sha256(archive) + "  " + ArchiveName + "\n";
            byte[] written = File.ReadAllBytes(archive + ".sha256");
            Assert.True(written.AsSpan().SequenceEqual(Encoding.ASCII.GetBytes(expected)),
                "Package-TestRelease.ps1 wrote " + Escape(written) + ", expected " + Escape(Encoding.ASCII.GetBytes(expected)));
            Assert.Equal(Sha256(archive), output.Trim());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [SkippableFact]
    public void TheVerifierAcceptsOnlyTheSha256sumFormat()
    {
        SkipWithout("python.exe", "-I", "-c", "import json");
        string script = Path.Combine(RepoFiles.Root, "tools", "Verify-TestRelease.py");
        Assert.True(File.Exists(script), "missing " + script);

        var directory = Directory.CreateTempSubdirectory("arena-release-checksum-");
        try
        {
            string archive = Path.Combine(directory.FullName, ArchiveName);
            File.WriteAllBytes(archive, ArchiveBytes());
            string hash = Sha256(archive);
            string good = hash + "  " + ArchiveName + "\n";

            // A null fragment means the verifier has to accept the line.
            var lines = new (string Name, byte[] Data, string? Fragment)[]
            {
                ("sha256sum format", Encoding.ASCII.GetBytes(good), null),
                ("CRLF line end (every asset up to 0.8.0)", Encoding.ASCII.GetBytes(hash + "  " + ArchiveName + "\r\n"), NotTheFormat),
                ("UTF-8 BOM", Encoding.UTF8.GetPreamble().Concat(Encoding.ASCII.GetBytes(good)).ToArray(), NotTheFormat),
                ("no line end", Encoding.ASCII.GetBytes(hash + "  " + ArchiveName), NotTheFormat),
                ("an empty second line", Encoding.ASCII.GetBytes(good + "\n"), NotTheFormat),
                ("one space", Encoding.ASCII.GetBytes(hash + " " + ArchiveName + "\n"), NotTheFormat),
                ("binary-mode marker", Encoding.ASCII.GetBytes(hash + " *" + ArchiveName + "\n"), NotTheFormat),
                ("upper-case hash", Encoding.ASCII.GetBytes(hash.ToUpperInvariant() + "  " + ArchiveName + "\n"), NotTheFormat),
                ("another archive name", Encoding.ASCII.GetBytes(hash + "  ArenaMode-9.9.8.zip\n"), "Checksum file names"),
                ("another hash", Encoding.ASCII.GetBytes(new string('0', 64) + "  " + ArchiveName + "\n"), "hash differs"),
            };
            var files = new (string Name, string Path, string? Fragment)[]
            {
                ("sidecar beside the archive", archive + ".sha256", null),
                ("sidecar of another name", Path.Combine(directory.FullName, "ArenaMode-9.9.8.zip.sha256"), "is not named"),
            };

            var plan = new Dictionary<string, object>
            {
                ["archive"] = archive,
                ["archiveName"] = ArchiveName,
                ["sha256"] = hash,
                ["lines"] = lines.Select((item, index) =>
                {
                    string path = Path.Combine(directory.FullName, "line-" + index.ToString(CultureInfo.InvariantCulture) + ".bin");
                    File.WriteAllBytes(path, item.Data);
                    return new Dictionary<string, string> { ["name"] = item.Name, ["path"] = path };
                }).ToList(),
                ["files"] = files.Select(item =>
                {
                    File.WriteAllText(item.Path, good, Encoding.ASCII);
                    return new Dictionary<string, string> { ["name"] = item.Name, ["path"] = item.Path };
                }).ToList(),
            };
            string planPath = Path.Combine(directory.FullName, "plan.json");
            File.WriteAllText(planPath, JsonSerializer.Serialize(plan));
            string runner = Path.Combine(directory.FullName, "runner.py");
            File.WriteAllText(runner, PythonRunner);

            Assert.True(ArenaWhitelistTests.TryRunProcess("python.exe", new[] { "-I", runner, script, planPath },
                out string output, out string errors, out int exitCode), "python.exe could not be started");
            Assert.True(exitCode == 0, "python.exe runner failed (" + exitCode.ToString(CultureInfo.InvariantCulture) + "):\n" + output + "\n" + errors);

            var results = new Dictionary<string, (string Status, string Message)>();
            foreach (string line in output.Split('\n'))
            {
                string[] parts = line.TrimEnd('\r').Split('\t', 3);
                if (parts.Length >= 2 && (parts[1] == "OK" || parts[1] == "FAIL")) results[parts[0]] = (parts[1], parts.Length == 3 ? parts[2] : string.Empty);
            }

            var problems = new List<string>();
            foreach (var (name, fragment) in lines.Select(item => (item.Name, item.Fragment)).Concat(files.Select(item => (item.Name, item.Fragment))))
            {
                if (!results.TryGetValue(name, out var result)) problems.Add(name + ": no result");
                else if (fragment == null && result.Status != "OK") problems.Add(name + ": refused: " + result.Message);
                else if (fragment != null && result.Status != "FAIL") problems.Add(name + ": accepted, expected a refusal naming '" + fragment + "'");
                else if (fragment != null && !result.Message.Contains(fragment, StringComparison.Ordinal))
                    problems.Add(name + ": refused for another reason (expected '" + fragment + "'): " + result.Message);
            }

            Assert.True(problems.Count == 0, "tools/Verify-TestRelease.py checksum check:\n" + string.Join("\n", problems));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private static void SkipWithout(string exe, params string[] probe)
        => Skip.IfNot(ArenaWhitelistTests.TryRunProcess(exe, probe, out _, out _, out int exitCode) && exitCode == 0,
            exe + " is needed to run the release script (PowerShell 7 and Python 3 are part of the build and package tooling)");

    /// <summary>Stand-in archive bytes: the checksum code only hashes the file, it never opens it as a ZIP.</summary>
    private static byte[] ArchiveBytes() => Encoding.ASCII.GetBytes("PK stand-in for a package archive\r\n");

    private static string Sha256(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    private static string Escape(byte[] data)
        => "\"" + string.Concat(data.Select(b => b switch
        {
            (byte)'\r' => "\\r",
            (byte)'\n' => "\\n",
            >= 0x20 and < 0x7f => ((char)b).ToString(),
            _ => "\\x" + b.ToString("x2", CultureInfo.InvariantCulture),
        })) + "\"";
}
