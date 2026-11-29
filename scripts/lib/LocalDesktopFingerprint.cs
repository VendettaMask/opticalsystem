using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace OpticalSystemDesign.LocalTools
{
    public static class BuildFingerprint
    {
        public static string[] Compute(string root, string[] names)
        {
            var all = new StringBuilder();
            var dependencies = new StringBuilder();
            var prefix = root.TrimEnd('\\', '/') + "\\";
            var dependency = new Regex(@"(\.csproj|\.props|\.targets|/packages\.lock\.json|(^|/)global\.json|(^|/)nuget\.config)$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            Array.Sort(names, StringComparer.Ordinal);
            using (var sha = SHA256.Create())
            {
                foreach (var name in names)
                {
                    var relative = name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                        ? name.Substring(prefix.Length).Replace('\\', '/') : "@external/" + name.Replace('\\', '/');
                    string hash;
                    using (var stream = new FileStream(name, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        hash = Hex(sha.ComputeHash(stream));
                    var line = relative + "\0" + hash + "\n";
                    all.Append(line);
                    if (dependency.IsMatch(relative)) dependencies.Append(line);
                }
                return new[] { Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(all.ToString()))),
                    Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(dependencies.ToString()))) };
            }
        }

        private static string Hex(byte[] bytes) { return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant(); }
    }
}
