global using Klocman.Extensions;
using System;
using System.Collections.Generic;

namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}

namespace System.Diagnostics.CodeAnalysis
{
    internal sealed class NotNullAttribute : Attribute { }
}

namespace System
{
    internal readonly record struct Index(int Value, bool IsFromEnd)
    {
        public int GetOffset(int length) => IsFromEnd ? length - Value : Value;
        public static implicit operator Index(int value) => new(value, false);
    }
    internal readonly record struct Range(Index Start, Index End);

    internal static class FrameworkExtensions
    {
        public static bool Contains(this string text, char value) => text.IndexOf(value) >= 0;
        public static bool EndsWith(this string text, char suffix) => text.Length != 0 && text[text.Length - 1] == suffix;

        public static IEnumerable<T> DistinctBy<T, TKey>(this IEnumerable<T> items,
            Func<T, TKey> key, IEqualityComparer<TKey> comparer = null)
        {
            var seen = new HashSet<TKey>(comparer);
            foreach (var item in items)
                if (seen.Add(key(item))) yield return item;
        }

        extension(Enum)
        {
            public static T[] GetValues<T>() where T : struct, Enum => (T[])Enum.GetValues(typeof(T));
        }
    }
}

namespace System.Text
{
    internal readonly struct Rune(int value)
    {
        public int Value => value;
        public int Utf16SequenceLength => value > 65535 ? 2 : 1;
        public override string ToString() => char.ConvertFromUtf32(value);
    }

    internal static class FrameworkText
    {
        public static IEnumerable<Rune> EnumerateRunes(this string text)
        {
            for (int i = 0; i < text.Length;)
            {
                var rune = new Rune(char.IsSurrogatePair(text, i) ? char.ConvertToUtf32(text, i)
                    : char.IsSurrogate(text[i]) ? 0xfffd : text[i]);
                yield return rune;
                i += rune.Utf16SequenceLength;
            }
        }
    }
}
