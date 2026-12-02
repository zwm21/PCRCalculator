using System;
using System.IO;
using PCRCaculator;

namespace BuildVersionTool
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            string projectRoot = args.Length > 0 && !string.IsNullOrWhiteSpace(args[0])
                ? Path.GetFullPath(args[0])
                : Directory.GetCurrentDirectory();

            string content = BuildVersionCollector.WriteBuildVersionResource(projectRoot);
            Console.WriteLine(content);
            return 0;
        }
    }
}
