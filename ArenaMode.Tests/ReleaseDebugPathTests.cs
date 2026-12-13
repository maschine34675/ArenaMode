using System.Collections.Immutable;
using System.Globalization;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;

namespace ArenaMode.Tests;

/// <summary>
/// The PDB path in the debug directory of a packaged binary. The compiler writes the PDB's full path into a CodeView
/// record of every DLL it builds with symbols, and up to 0.8.0 the Client, BigBrainCompat and Gate DLLs of a package
/// named the build machine's folder there. tools/Package-TestRelease.ps1 now maps its source snapshots to /_/
/// (PathMap), and tools/Verify-TestRelease.py refuses a packaged binary whose debug directory names any other path.
/// The one binary it spares, by its hash, is the published Core 1.0.28, which only a Redeploy release can replace.
///
/// The check is imported from the real verifier and run on this test assembly with its CodeView path rewritten in
/// place. System.Reflection.Metadata reads the untouched assembly, as the reference for the verifier's own PE reader.
/// </summary>
public sealed class ReleaseDebugPathTests
{
    /// <summary>The fragment of the verifier's refusal of a PDB path that is not neutral.</summary>
    private const string BuildMachinePath = "Build machine path";

    /// <summary>CodeView record: "RSDS", the PDB's GUID and age, then the path and a NUL.</summary>
    private const int CodeViewPathOffset = 24;

    private const string PythonRunner = """
        import importlib.util, json, sys

        spec = importlib.util.spec_from_file_location('verify_test_release', sys.argv[1])
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        with open(sys.argv[2], encoding='utf-8') as handle:
            plan = json.load(handle)


        def report(name, action):
            try:
                print(name + '\tOK\t' + json.dumps(action()))
            except AssertionError as error:
                print(name + '\tFAIL\t' + str(error).replace('\n', ' '))


        for case in plan:
            with open(case['path'], 'rb') as image_file:
                data = image_file.read()
            if case['readOnly']:
                report(case['name'], lambda: module.read_codeview_pdb_paths(data))
            elif case['packagedAs']:
                report(case['name'], lambda: module.check_packaged_binary(case['packagedAs'], data))
            else:
                report(case['name'], lambda: module.check_debug_paths(case['name'], data))
        """;

    /// <summary>
    /// One image for the verifier: the PDB paths it has to report, or the fragment of its refusal. ReadOnly only reads
    /// the paths; PackagedAs runs the package's own check under that ZIP path (which spares one published Core by hash).
    /// </summary>
    private sealed record Case(string Name, byte[] Image, string[]? Paths, string? Fragment, bool ReadOnly = false, string? PackagedAs = null);

    private const string PackagedCore = "BepInEx/plugins/maschine-Redeploy.Core.dll";

    [SkippableFact]
    public void TheVerifierRefusesBuildMachinePathsInTheDebugDirectory()
    {
        Skip.IfNot(ArenaWhitelistTests.TryRunProcess("python.exe", new[] { "-I", "-c", "import json" }, out _, out _, out int probe) && probe == 0,
            "python.exe is needed to run the release script (Python 3 is part of the package tooling)");
        string script = Path.Combine(RepoFiles.Root, "tools", "Verify-TestRelease.py");
        Assert.True(File.Exists(script), "missing " + script);

        byte[] image = File.ReadAllBytes(typeof(ReleaseDebugPathTests).Assembly.Location);
        DebugDirectoryEntry codeView;
        string original;
        int debugSizeField;
        using (var reader = new PEReader(ImmutableArray.Create(image)))
        {
            codeView = reader.ReadDebugDirectory().Single(entry => entry.Type == DebugDirectoryEntryType.CodeView);
            original = reader.ReadCodeViewDebugDirectoryData(codeView).Path;
            var header = reader.PEHeaders.PEHeader!;
            // The size of data directory 6 (debug), after the optional header's fixed fields.
            debugSizeField = reader.PEHeaders.PEHeaderStartOffset + (header.Magic == PEMagic.PE32 ? 96 : 112) + 6 * 8 + 4;
            Assert.Equal(header.DebugTableDirectory.Size, BitConverter.ToInt32(image, debugSizeField));
        }

        int room = codeView.DataSize - CodeViewPathOffset - 1;
        byte[] WithPath(byte[] path)
        {
            Assert.True(path.Length <= room, "the test assembly's PDB path leaves " + room.ToString(CultureInfo.InvariantCulture) + " bytes");
            byte[] copy = (byte[])image.Clone();
            copy.AsSpan(codeView.DataPointer + CodeViewPathOffset, room).Clear();
            path.CopyTo(copy, codeView.DataPointer + CodeViewPathOffset);
            return copy;
        }
        Case Accepted(string name, string path) => new(name, WithPath(Encoding.UTF8.GetBytes(path)), new[] { path }, null);
        Case Refused(string name, string path) => new(name, WithPath(Encoding.UTF8.GetBytes(path)), null, BuildMachinePath);

        byte[] withoutDebugDirectory = (byte[])image.Clone();
        BitConverter.GetBytes(0).CopyTo(withoutDebugDirectory, debugSizeField);
        var cases = new[]
        {
            new Case("this assembly as built", image, new[] { original }, null, ReadOnly: true),
            Accepted("a path below /_/ (PathMap of the packaging build)", "/_/ArenaMode/obj/Release/x.pdb"),
            Accepted("a bare file name", "x.pdb"),
            new Case("no debug directory", withoutDebugDirectory, Array.Empty<string>(), null),
            Refused("a drive path (the Client, BigBrainCompat and Gate up to 0.8.0)", @"D:\SPT41\obj\Release\x.pdb"),
            Refused("a user profile path", @"C:\Users\dev\obj\x.pdb"),
            Refused("a drive path with forward slashes", "D:/SPT41/obj/x.pdb"),
            Refused("a UNC path", @"\\host\share\obj\x.pdb"),
            Refused("a POSIX home path", "/home/dev/obj/x.pdb"),
            Refused("a backslash below /_/ (an unmapped separator)", @"/_/ArenaMode\obj\x.pdb"),
            Refused("a drive below /_/", "/_/C:/obj/x.pdb"),
            Refused("a relative path", "obj/Release/x.pdb"),
            // Only the published Core 1.0.28 is spared, by its hash: any other Core is checked like every binary.
            new Case("a Core built elsewhere", WithPath(Encoding.UTF8.GetBytes(@"D:\Redeploy\obj\x.pdb")), null, BuildMachinePath, PackagedAs: PackagedCore),
            new Case("a Core with a mapped path", WithPath(Encoding.UTF8.GetBytes("/_/Redeploy/obj/x.pdb")), new[] { "/_/Redeploy/obj/x.pdb" }, null, PackagedAs: PackagedCore),
            new Case("a path that is not UTF-8", WithPath(new byte[] { (byte)'/', (byte)'_', (byte)'/', 0xFF, (byte)'x', (byte)'.', (byte)'p', (byte)'d', (byte)'b' }), null, BuildMachinePath),
            new Case("the DOS header alone", image.AsSpan(0, 0x40).ToArray(), null, "PE image"),
        };

        var directory = Directory.CreateTempSubdirectory("arena-release-debug-path-");
        try
        {
            var plan = cases.Select((item, index) =>
            {
                string path = Path.Combine(directory.FullName, "image-" + index.ToString(CultureInfo.InvariantCulture) + ".dll");
                File.WriteAllBytes(path, item.Image);
                return new Dictionary<string, object?> { ["name"] = item.Name, ["path"] = path, ["readOnly"] = item.ReadOnly, ["packagedAs"] = item.PackagedAs };
            }).ToList();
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
                if (parts.Length == 3 && (parts[1] == "OK" || parts[1] == "FAIL")) results[parts[0]] = (parts[1], parts[2]);
            }

            var problems = new List<string>();
            foreach (var item in cases)
            {
                if (!results.TryGetValue(item.Name, out var result)) problems.Add(item.Name + ": no result");
                else if (item.Fragment == null && result.Status != "OK") problems.Add(item.Name + ": refused: " + result.Message);
                else if (item.Fragment == null && !JsonSerializer.Deserialize<string[]>(result.Message)!.SequenceEqual(item.Paths!))
                    problems.Add(item.Name + ": read " + result.Message + ", expected " + JsonSerializer.Serialize(item.Paths));
                else if (item.Fragment != null && result.Status != "FAIL") problems.Add(item.Name + ": accepted, expected a refusal naming '" + item.Fragment + "'");
                else if (item.Fragment != null && !result.Message.Contains(item.Fragment, StringComparison.Ordinal))
                    problems.Add(item.Name + ": refused for another reason (expected '" + item.Fragment + "'): " + result.Message);
            }

            Assert.True(problems.Count == 0, "tools/Verify-TestRelease.py debug path check:\n" + string.Join("\n", problems));
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
