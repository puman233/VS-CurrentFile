using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace VSCurrentFile
{
    public static class Store
    {
        public const string Version = "1.1.1";
        public static string DefaultRoot
        {
            get
            {
#if DEBUG
                // Process-local injection for an isolated GUI test host; absent from Release IL.
                string testRoot = Environment.GetEnvironmentVariable("VS_CURRENT_FILE_TEST_STATE");
                if (!string.IsNullOrWhiteSpace(testRoot)) return Path.GetFullPath(testRoot);
#endif
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VS-CurrentFile");
            }
        }
        public static readonly Encoding Utf8 = new UTF8Encoding(false);
        public static T Read<T>(string file) => new JavaScriptSerializer().Deserialize<T>(File.ReadAllText(file, Utf8));
        public static void Write(string file, object value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, new JavaScriptSerializer().Serialize(value), Utf8);
            if (File.Exists(file)) File.Replace(temp, file, null); else File.Move(temp, file);
        }
        public static string Hash(string value)
        {
            using (var sha = SHA256.Create()) return string.Concat(sha.ComputeHash(Utf8.GetBytes(value)).Select(b => b.ToString("x2")));
        }
        public static string Quote(string value)
        {
            var result = new StringBuilder("\""); int slashes = 0;
            foreach (char c in value)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') { result.Append('\\', slashes * 2 + 1).Append(c); slashes = 0; continue; }
                result.Append('\\', slashes).Append(c); slashes = 0;
            }
            return result.Append('\\', slashes * 2).Append('"').ToString();
        }
        public static void Audit(string root, object value)
        {
            try
            {
                Directory.CreateDirectory(root);
                using (var mutex = new Mutex(false, "Local\\VSCurrentFileLog-" + Hash(Path.GetFullPath(root).ToUpperInvariant())))
                {
                    try { mutex.WaitOne(); } catch (AbandonedMutexException) { }
                    try { File.AppendAllText(Path.Combine(root, "launch-events.jsonl"), new JavaScriptSerializer().Serialize(value) + "\n", Utf8); }
                    finally { mutex.ReleaseMutex(); }
                }
            }
            catch { /* Logging must not change launch or cleanup decisions. */ }
        }
        public static void Within(string file, string root)
        {
            string full = Path.GetFullPath(file), parent = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            if (!full.StartsWith(parent, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Path is outside tool storage.");
            for (var dir = new DirectoryInfo(Path.GetDirectoryName(full)); dir != null; dir = dir.Parent)
                if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("Linked storage directories are not supported.");
            if (File.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("Linked storage files are not supported.");
        }
    }

    public sealed class BuildResult
    {
        public bool success { get; set; }
        public string source { get; set; }
        public string configuration { get; set; }
        public string executable { get; set; }
        public string workingDirectory { get; set; }
        public string manifest { get; set; }
        public string error { get; set; }
    }
    public sealed class RunRecord
    {
        public string Id { get; set; }
        public string Source { get; set; }
        public string Executable { get; set; }
        public string Phase { get; set; }
        public int ProcessId { get; set; }
        public long CreationFileTime { get; set; }
        public bool DeleteExe { get; set; }
    }

    public static class Builder
    {
        private static int Run(string exe, string arguments, string cwd, IDictionary<string, string> environment, Action<string> log)
        {
            var start = new ProcessStartInfo(exe, arguments) { WorkingDirectory = cwd, UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.Default, StandardErrorEncoding = Encoding.Default };
            if (environment != null) foreach (var pair in environment) start.EnvironmentVariables[pair.Key] = pair.Value;
            using (var process = new Process { StartInfo = start })
            {
                process.OutputDataReceived += (s, e) => { if (e.Data != null) log(e.Data); };
                process.ErrorDataReceived += (s, e) => { if (e.Data != null) log(e.Data); };
                process.Start(); process.BeginOutputReadLine(); process.BeginErrorReadLine(); process.WaitForExit(); return process.ExitCode;
            }
        }
        public static BuildResult Build(string source, string configuration, string vsRoot, string root, Action<string> log,
            string cStandard = "c17", string cppStandard = "c++20", string workingDirectory = null)
        {
            var result = new BuildResult { success = false, source = source, configuration = configuration };
            string manifest = null; RunRecord record = null;
            try
            {
                source = Path.GetFullPath(source); result.source = source;
                if (!File.Exists(source)) throw new InvalidOperationException("Save the source file before building.");
                bool isC = Path.GetExtension(source).Equals(".c", StringComparison.OrdinalIgnoreCase);
                if (!isC && !Path.GetExtension(source).Equals(".cpp", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Only .c and .cpp are supported.");
                var options = SettingsValues.Factory(); options.Configuration = configuration;
                options.CStandard = cStandard; options.CppStandard = cppStandard;
                if (workingDirectory != null) options.WorkingDirectory = new DirectorySettings { Kind = "Custom", CustomPath = workingDirectory };
                string resolvedDirectory = options.ResolveWorkingDirectory(source, null);
                string key = Store.Hash(source.ToUpperInvariant());
                string dir = Path.Combine(root, "Cache", Store.Version, key, configuration, Guid.NewGuid().ToString("N"));
                Store.Within(Path.Combine(dir, "program.exe"), Path.Combine(root, "Cache"));
                Directory.CreateDirectory(dir);
                manifest = Path.Combine(dir, "run.json");
                record = new RunRecord { Id = Path.GetFileName(dir), Source = source, Executable = Path.Combine(dir, "program.exe"), Phase = "building" };
                Store.Write(manifest, record);
                using (var buildLock = new FileStream(Path.Combine(dir, "run.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                {
                    string dev = Path.Combine(Path.GetFullPath(vsRoot), "Common7", "Tools", "VsDevCmd.bat");
                    if (!File.Exists(dev)) throw new InvalidOperationException("VS C++ development environment not found.");
                    // Only the trusted VS installation path enters cmd; source paths never enter a shell.
                    var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    string command = "/d /s /c \"call " + Store.Quote(dev) + " -no_logo -arch=x64 -host_arch=x64 >nul && set\"";
                    int code = Run(Environment.GetEnvironmentVariable("ComSpec"), command, dir, null, line => {
                        int separator = line.IndexOf('='); if (separator > 0) lock (environment) environment[line.Substring(0, separator)] = line.Substring(separator + 1);
                    });
                    if (code != 0 || !environment.ContainsKey("VCToolsInstallDir")) throw new InvalidOperationException("Install MSVC x64 using the Desktop development with C++ workload.");
                    string bin = Path.Combine(environment["VCToolsInstallDir"], "bin", "Hostx64", "x64");
                    string compiler = Path.Combine(bin, "cl.exe");
                    string common = "/nologo /utf-8 /W3 /D_CRT_SECURE_NO_WARNINGS /c " +
                        (configuration == "Debug" ? "/Od /Z7 /MDd " : "/O2 /Z7 /MD ");
                    log("[Compile] " + source);
                    string obj = Path.Combine(dir, "program.obj"), consoleObj = Path.Combine(dir, "console.obj");
                    code = Run(compiler, common + (isC ? "/TC /std:" + cStandard + " " : "/TP /std:" + cppStandard + " /EHsc ") + Store.Quote(source) + " /Fo" + Store.Quote(obj), dir, environment, log);
                    if (code != 0) throw new InvalidOperationException("Compilation failed; no executable was handed off.");
                    string console = Path.Combine(Path.GetDirectoryName(typeof(Builder).Assembly.Location), "ConsoleUtf8.c");
                    code = Run(compiler, common + "/TC " + Store.Quote(console) + " /Fo" + Store.Quote(consoleObj), dir, environment, log);
                    if (code != 0) throw new InvalidOperationException("Console support compilation failed.");
                    code = Run(Path.Combine(bin, "link.exe"), "/nologo /DEBUG /SUBSYSTEM:CONSOLE /OUT:" + Store.Quote(record.Executable) +
                        " /PDB:" + Store.Quote(Path.Combine(dir, "program.pdb")) + " " + Store.Quote(obj) + " " + Store.Quote(consoleObj), dir, environment, log);
                    if (code != 0 || !File.Exists(record.Executable)) throw new InvalidOperationException("Link failed. This mode requires a standalone main; use native project mode for multi-source programs.");
                    record.Phase = "ready"; Store.Write(manifest, record);
                    result.success = true; result.executable = record.Executable; result.manifest = manifest; result.workingDirectory = resolvedDirectory;
                }
            }
            catch (Exception ex)
            {
                result.error = ex.Message; log("[VS Current File] " + ex.Message);
                if (record != null) { record.Phase = "failed"; Store.Write(manifest, record); }
            }
            return result;
        }
    }

    public static class Cleanup
    {
        private static RunRecord Validate(string root, string manifest)
        {
            Store.Within(manifest, Path.Combine(root, "Cache"));
            if (Path.GetFileName(manifest) != "run.json") throw new InvalidOperationException("Not a run manifest.");
            RunRecord record;
            try { record = Store.Read<RunRecord>(manifest); }
            catch (Exception ex) when (ex is ArgumentException || ex is FormatException)
            { throw new InvalidOperationException("Run manifest is not valid JSON.", ex); }
            if (record == null || string.IsNullOrWhiteSpace(record.Id) || string.IsNullOrWhiteSpace(record.Executable))
                throw new InvalidOperationException("Run manifest is missing its identity.");
            string dir = Path.GetDirectoryName(Path.GetFullPath(manifest));
            if (record.Id != Path.GetFileName(dir) || !string.Equals(Path.GetFullPath(record.Executable), Path.Combine(dir, "program.exe"), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Run identity does not match its cache directory.");
            Store.Within(record.Executable, Path.Combine(root, "Cache")); return record;
        }
        public static void Watch(string root, string manifest, int pid, long creationFileTime, bool deleteExe)
        {
            Validate(root, manifest);
            Process target = null;
            try
            {
                target = Process.GetProcessById(pid);
                // Unknown or reused process identity must not alter the pending run record.
                if (creationFileTime <= 0 || target.StartTime.ToUniversalTime().ToFileTimeUtc() != creationFileTime) { target.Dispose(); return; }
            }
            catch (ArgumentException) { /* A very short program may have already exited. */ }
            using (target)
            {
                using (var gate = new FileStream(Path.Combine(Path.GetDirectoryName(manifest), "run.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                {
                    var record = Validate(root, manifest);
                    record.ProcessId = pid; record.CreationFileTime = creationFileTime; record.DeleteExe = deleteExe; record.Phase = "running";
                    Store.Write(manifest, record);
                }
                target?.WaitForExit();
            }
            using (var gate = new FileStream(Path.Combine(Path.GetDirectoryName(manifest), "run.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                var record = Validate(root, manifest); record.Phase = "exited"; Store.Write(manifest, record);
            }
            Retry(root, manifest);
        }
        public static bool Retry(string root, string manifest)
        {
            Validate(root, manifest);
            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    using (var gate = new FileStream(Path.Combine(Path.GetDirectoryName(manifest), "run.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                    {
                        var record = Validate(root, manifest);
                        if (record.Phase != "exited" || !record.DeleteExe) return false;
                        bool existed = File.Exists(record.Executable);
                        File.Delete(record.Executable); record.Phase = "cleaned"; Store.Write(manifest, record);
                        if (existed) Store.Audit(root, new { phase = "exe-deleted", executable = record.Executable, utc = DateTime.UtcNow }); return existed;
                    }
                }
                catch (IOException) { Thread.Sleep(250); }
                catch (UnauthorizedAccessException) { Thread.Sleep(250); }
            }
            return false;
        }
        public static int Sweep(string root, bool clearAll)
        {
            string cache = Path.Combine(root, "Cache"); if (!Directory.Exists(cache)) return 0;
            int count = 0;
            // Enumerate only the fixed cache hierarchy, and reject links before descending.
            foreach (var version in Directories(cache)) foreach (var source in Directories(version)) foreach (var config in Directories(source)) foreach (var run in Directories(config))
            {
                string manifest = Path.Combine(run, "run.json"); if (!File.Exists(manifest)) continue;
                try
                {
                    var record = Validate(root, manifest);
                    if (record.Phase == "running")
                    {
                        bool gone;
                        try { using (var p = Process.GetProcessById(record.ProcessId)) gone = record.CreationFileTime > 0 && p.StartTime.ToUniversalTime().ToFileTimeUtc() != record.CreationFileTime; }
                        catch (ArgumentException) { gone = true; }
                        if (gone) using (var gate = new FileStream(Path.Combine(run, "run.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                        { record = Validate(root, manifest); record.Phase = "exited"; Store.Write(manifest, record); }
                    }
                    bool changed = Retry(root, manifest);
                    if (clearAll)
                    {
                        using (var gate = new FileStream(Path.Combine(run, "run.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                        {
                            record = Validate(root, manifest);
                            if (record.Phase != "exited" && record.Phase != "cleaned" && record.Phase != "failed") continue;
                            // Never recurse or follow links; remove only our known flat run artifacts.
                            foreach (string name in new[] { "program.exe", "program.obj", "console.obj", "program.pdb", "program.ilk" })
                            { string file = Path.Combine(run, name); Store.Within(file, cache); if (File.Exists(file)) { File.Delete(file); changed = true; } }
                        }
                    }
                    if (changed) count++;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException)
                { Store.Audit(root, new { phase = "cleanup-skipped", run = Path.GetFileName(run), reason = ex.GetType().Name, utc = DateTime.UtcNow }); }
            }
            return count;
        }
        private static IEnumerable<string> Directories(string path) => Directory.EnumerateDirectories(path).Where(dir => (File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0);
    }
}
