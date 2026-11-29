using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using VSCurrentFile;

internal static class Program
{
    private static string Required(Dictionary<string, string> options, string name)
    {
        string value;
        if (!options.TryGetValue(name, out value) || string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Missing option " + name + ". See --help.");
        return value;
    }

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Store.Utf8;
        try
        {
            if (args.Length == 1 && args[0] == "--version") { Console.WriteLine(Store.Version); return 0; }
            if (args.Length == 1 && (args[0] == "--help" || args[0] == "help"))
            {
                Console.WriteLine("Commands: build, doctor, watch, sweep, clear");
                Console.WriteLine("build --source FILE --configuration Debug|Release --vs VSROOT --result FILE [--include DIRECTORY]... [--define NAME[=VALUE]]...");
                Console.WriteLine("  Optional: --c-standard c11|c17 --cpp-standard c++14|c++17|c++20 --working-directory DIRECTORY");
                Console.WriteLine("doctor --vs VSROOT [--result FILE]   Print a JSON environment report without launching Visual Studio.");
                Console.WriteLine("watch --manifest FILE --pid PID --created FILETIME --delete True|False");
                Console.WriteLine("All commands accept --state DIRECTORY. Result files must be inside its Requests directory.");
                return 0;
            }
            if (args.Length == 0) throw new ArgumentException("Choose build, doctor, watch, sweep or clear. See --help.");
            var allowed = new HashSet<string>(StringComparer.Ordinal) { "--state" };
            switch (args[0])
            {
                case "build":
                    allowed.UnionWith(new[] { "--source", "--configuration", "--vs", "--result", "--c-standard", "--cpp-standard", "--working-directory", "--include", "--define" }); break;
                case "doctor": allowed.UnionWith(new[] { "--vs", "--result" }); break;
                case "watch": allowed.UnionWith(new[] { "--manifest", "--pid", "--created", "--delete" }); break;
                case "sweep": case "clear": break;
                default: throw new ArgumentException("Unknown command. See --help.");
            }
            if ((args.Length - 1) % 2 != 0) throw new ArgumentException("Each option requires a value. See --help.");
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            var includes = new List<string>();
            var definitions = new List<string>();
            for (int i = 1; i < args.Length; i += 2)
            {
                string name = args[i];
                if (!allowed.Contains(name)) throw new ArgumentException("Unknown option " + name + ". See --help.");
                if (name == "--include") includes.Add(args[i + 1]);
                else if (name == "--define") definitions.Add(args[i + 1]);
                else
                {
                    if (options.ContainsKey(name)) throw new ArgumentException("Duplicate option " + name + ".");
                    options.Add(name, args[i + 1]);
                }
            }
            string root = options.ContainsKey("--state") ? Path.GetFullPath(Required(options, "--state")) : Store.DefaultRoot;
            switch (args[0])
            {
                case "build":
                    string result = Required(options, "--result");
                    Store.Within(result, Path.Combine(root, "Requests"));
                    var built = Builder.Build(Required(options, "--source"), Required(options, "--configuration"), Required(options, "--vs"), root, Console.WriteLine,
                        options.ContainsKey("--c-standard") ? options["--c-standard"] : "c17",
                        options.ContainsKey("--cpp-standard") ? options["--cpp-standard"] : "c++20",
                        options.ContainsKey("--working-directory") ? options["--working-directory"] : null,
                        includes, definitions);
                    Store.Write(result, built); return built.success ? 0 : 1;
                case "doctor":
                    if (options.ContainsKey("--result")) Store.Within(Required(options, "--result"), Path.Combine(root, "Requests"));
                    var health = ToolchainHealth.Check(Required(options, "--vs"));
                    if (options.ContainsKey("--result")) Store.Write(options["--result"], health);
                    Console.WriteLine(new JavaScriptSerializer().Serialize(health));
                    return health.success ? 0 : 1;
                case "watch":
                    Cleanup.Watch(root, Required(options, "--manifest"), int.Parse(Required(options, "--pid")), long.Parse(Required(options, "--created")), bool.Parse(Required(options, "--delete"))); return 0;
                case "sweep": Console.WriteLine(Cleanup.Sweep(root, false)); return 0;
                case "clear": Console.WriteLine(Cleanup.Sweep(root, true)); return 0;
                default: throw new ArgumentException("Unknown command.");
            }
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}
