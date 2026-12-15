using System.Diagnostics;

namespace LightUninstall;

// Keep the application logic shared with the modern WPF build.
internal static class FrameworkExtensions
{
    extension(Enum)
    {
        public static T Parse<T>(string text) where T : struct, Enum => (T)Enum.Parse(typeof(T), text);
        public static T[] GetValues<T>() where T : struct, Enum => (T[])Enum.GetValues(typeof(T));
    }

    public static bool StartsWith(this string value, char prefix) => value.Length > 0 && value[0] == prefix;
    public static bool EndsWith(this string value, char suffix) => value.Length > 0 && value[value.Length - 1] == suffix;
    public static bool Contains(this string text, string value, StringComparison comparison) =>
        text.IndexOf(value, comparison) >= 0;

    public static void Deconstruct<TKey, TValue>(this KeyValuePair<TKey, TValue> pair, out TKey key, out TValue value)
    {
        key = pair.Key;
        value = pair.Value;
    }

    public static bool TryAdd<TKey, TValue>(this Dictionary<TKey, TValue> map, TKey key, TValue value)
    {
        if (map.ContainsKey(key)) return false;
        map.Add(key, value);
        return true;
    }

    public static bool Remove<TKey, TValue>(this Dictionary<TKey, TValue> map, TKey key, out TValue value) =>
        map.TryGetValue(key, out value) && map.Remove(key);

    public static TValue? GetValueOrDefault<TKey, TValue>(this Dictionary<TKey, TValue> map, TKey key) =>
        map.TryGetValue(key, out var value) ? value : default;

    public static IEnumerable<T> DistinctBy<T, TKey>(this IEnumerable<T> source, Func<T, TKey> key)
    {
        var seen = new HashSet<TKey>();
        foreach (var value in source)
            if (seen.Add(key(value))) yield return value;
    }

    public static bool TryPeek<T>(this Stack<T> stack, out T value)
    {
        value = stack.Count > 0 ? stack.Peek() : default!;
        return stack.Count > 0;
    }

    public static bool TryPop<T>(this Stack<T> stack, out T value)
    {
        if (!stack.TryPeek(out value)) return false;
        stack.Pop();
        return true;
    }

    internal static async Task WaitForExitAsync(this Process process, CancellationToken stop)
    {
        var exited = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnExit(object? sender, EventArgs args) => exited.TrySetResult(true);
        process.Exited += OnExit;
        try
        {
            process.EnableRaisingEvents = true;
            if (process.HasExited) return;
            using var registration = stop.Register(() => exited.TrySetCanceled());
            await exited.Task.ConfigureAwait(false);
        }
        finally { process.Exited -= OnExit; }
    }
}
