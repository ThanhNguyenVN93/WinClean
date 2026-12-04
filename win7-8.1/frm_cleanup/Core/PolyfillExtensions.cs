using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace System.Runtime.CompilerServices
{
    internal static class PolyfillExtensions
    {
        public static void Kill(this Process process, bool entireProcessTree)
        {
            if (entireProcessTree)
            {
                try
                {
                    using var killer = new Process
                    {
                        StartInfo = new ProcessStartInfo("taskkill", $"/PID {process.Id} /T /F")
                        {
                            UseShellExecute = false,
                            CreateNoWindow = true
                        }
                    };
                    killer.Start();
                    killer.WaitForExit(5000);
                    return;
                }
                catch { }
            }
            process.Kill();
        }

        public static Task WaitForExitAsync(this Process process, CancellationToken token = default)
        {
            if (process.HasExited) return Task.CompletedTask;
            var tcs = new TaskCompletionSource<bool>();
            process.EnableRaisingEvents = true;
            void OnExit(object? s, EventArgs e) => tcs.TrySetResult(true);
            process.Exited += OnExit;
            if (token != default)
                token.Register(() => tcs.TrySetCanceled());
            if (process.HasExited) tcs.TrySetResult(true);
            return tcs.Task;
        }

        public static void AddArg(this ProcessStartInfo psi, string arg)
        {
            string quoted = arg.Contains(' ') || arg.Contains('"')
                ? "\"" + arg.Replace("\"", "\\\"") + "\""
                : arg;
            psi.Arguments = string.IsNullOrEmpty(psi.Arguments) ? quoted : psi.Arguments + " " + quoted;
        }

        public static void ExtractToDirectory(this ZipArchive archive, string destinationDirectoryName, bool overwriteFiles)
        {
            foreach (var entry in archive.Entries)
            {
                string destPath = Path.Combine(destinationDirectoryName, entry.FullName);
                string? dir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                if (string.IsNullOrEmpty(entry.Name)) continue; // directory entry
                entry.ExtractToFile(destPath, overwriteFiles);
            }
        }
        public static void Deconstruct<TKey, TValue>(this KeyValuePair<TKey, TValue> kvp, out TKey key, out TValue value)
        {
            key = kvp.Key;
            value = kvp.Value;
        }

        public static TValue? GetValueOrDefault<TKey, TValue>(this IDictionary<TKey, TValue> dict, TKey key)
        {
            return dict.TryGetValue(key, out var value) ? value : default;
        }

        public static TValue GetValueOrDefault<TKey, TValue>(this IDictionary<TKey, TValue> dict, TKey key, TValue defaultValue)
        {
            return dict.TryGetValue(key, out var value) ? value : defaultValue;
        }

        public static IEnumerable<T> TakeLast<T>(this IEnumerable<T> source, int count)
        {
            var list = source as IList<T> ?? source.ToList();
            return count <= 0 ? Enumerable.Empty<T>() : list.Skip(Math.Max(0, list.Count - count));
        }

        public static void ReadExactly(this Stream stream, byte[] buffer, int offset, int count)
        {
            int read = 0;
            while (read < count)
            {
                int n = stream.Read(buffer, offset + read, count - read);
                if (n == 0) throw new EndOfStreamException();
                read += n;
            }
        }

        public static void ReadExactly(this Stream stream, byte[] buffer)
        {
            stream.ReadExactly(buffer, 0, buffer.Length);
        }
    }
}

internal static class ArrayCompat
{
    public static byte[] SubArray(byte[] source, int offset, int length)
    {
        var result = new byte[length];
        Array.Copy(source, offset, result, 0, length);
        return result;
    }
}

internal static class MathCompat
{
    public static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
    public static double Clamp(double value, double min, double max) => value < min ? min : value > max ? max : value;
    public static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;
    public static long Clamp(long value, long min, long max) => value < min ? min : value > max ? max : value;
}

internal static class RandomCompat
{
    [ThreadStatic] private static Random? _instance;
    public static Random Shared => _instance ??= new Random();
}
