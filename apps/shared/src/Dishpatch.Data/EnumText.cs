using System.Text.Json;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Dishpatch.Data;

/// <summary>
/// An enum as text, "OnTheWay" as "on_the_way": in the database (readable in SQL, and safe when the
/// enum's order changes) and in the metrics' labels.
/// </summary>
public static class EnumText
{
    public static string Of<T>(T value)
        where T : struct, Enum => Names<T>.Texts[value];

    internal static string CheckSql<T>(string column)
        where T : struct, Enum =>
        $"{column} IN ({string.Join(", ", Enum.GetValues<T>().Select(value => $"'{Of(value)}'"))})";

    internal sealed class Converter<T>() : ValueConverter<T, string>(value => Of(value), text => Names<T>.Values[text])
        where T : struct, Enum;

    private static class Names<T>
        where T : struct, Enum
    {
        public static readonly Dictionary<T, string> Texts = Enum.GetValues<T>()
            .ToDictionary(value => value, value => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString()));

        public static readonly Dictionary<string, T> Values = Texts.ToDictionary(pair => pair.Value, pair => pair.Key);
    }
}
