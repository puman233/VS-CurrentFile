// Normalize MSVC include diagnostics before Ninja reads them. Windows short-path
// compiler invocations may select different language resources than CMake's probe.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

internal static class CompilerLauncher
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetLongPathName(string path, StringBuilder result, uint length);

    private static string Quote(string value)
    {
        var text = new StringBuilder("\""); int slashes = 0;
        foreach (char c in value)
        {
            if (c == '\\') { slashes++; continue; }
            if (c == '"') { text.Append('\\', slashes * 2 + 1).Append(c); slashes = 0; continue; }
            text.Append('\\', slashes).Append(c); slashes = 0;
        }
        return text.Append('\\', slashes * 2).Append('"').ToString();
    }

    private static void Output(string line)
    {
        if (line == null) return;
        const string chinese = "注意: 包含文件:";
        const string english = "Note: including file:";
        if (line.StartsWith(chinese, StringComparison.Ordinal)) line = english + " " + line.Substring(chinese.Length).TrimStart();
        Console.WriteLine(line);
    }

    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args.Length == 0) return 1;
        var fullPath = new StringBuilder(32768);
        string compiler = GetLongPathName(args[0], fullPath, (uint)fullPath.Capacity) > 0 ? fullPath.ToString() : args[0];
        var command = new StringBuilder();
        for (int i = 1; i < args.Length; i++) command.Append(Quote(args[i])).Append(' ');
        var start = new ProcessStartInfo(compiler, command.ToString()) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            // MSVC's redirected diagnostic stream uses the Windows ANSI code page,
            // independently of /utf-8 (which controls source and execution charsets).
            StandardOutputEncoding = Encoding.Default, StandardErrorEncoding = Encoding.Default
        };
        start.EnvironmentVariables["VSLANG"] = "1033";
        using (var process = new Process { StartInfo = start })
        {
            process.OutputDataReceived += (s, e) => Output(e.Data);
            process.ErrorDataReceived += (s, e) => Output(e.Data);
            process.Start(); process.BeginOutputReadLine(); process.BeginErrorReadLine(); process.WaitForExit();
            return process.ExitCode;
        }
    }
}
