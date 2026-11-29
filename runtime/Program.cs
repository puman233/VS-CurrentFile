using System;
using System.Collections.Generic;
using System.IO;
using VSCurrentFile;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Store.Utf8;
        try
        {
            if (args.Length == 1 && args[0] == "--version") { Console.WriteLine(Store.Version); return 0; }
            if (args.Length == 0) throw new ArgumentException("Commands: build, watch, sweep, clear");
            if ((args.Length - 1) % 2 != 0) throw new ArgumentException("Each option requires a value.");
            var options = new Dictionary<string, string>();
            for (int i = 1; i < args.Length; i += 2) options.Add(args[i], args[i + 1]);
            string root = options.ContainsKey("--state") ? Path.GetFullPath(options["--state"]) : Store.DefaultRoot;
            switch (args[0])
            {
                case "build":
                    string result = options["--result"];
                    Store.Within(result, Path.Combine(root, "Requests"));
                    var built = Builder.Build(options["--source"], options["--configuration"], options["--vs"], root, Console.WriteLine,
                        options.ContainsKey("--c-standard") ? options["--c-standard"] : "c17",
                        options.ContainsKey("--cpp-standard") ? options["--cpp-standard"] : "c++20",
                        options.ContainsKey("--working-directory") ? options["--working-directory"] : null);
                    Store.Write(result, built); return built.success ? 0 : 1;
                case "watch":
                    Cleanup.Watch(root, options["--manifest"], int.Parse(options["--pid"]), long.Parse(options["--created"]), bool.Parse(options["--delete"])); return 0;
                case "sweep": Console.WriteLine(Cleanup.Sweep(root, false)); return 0;
                case "clear": Console.WriteLine(Cleanup.Sweep(root, true)); return 0;
                default: throw new ArgumentException("Unknown command.");
            }
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}
