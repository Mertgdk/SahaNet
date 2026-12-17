using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace SahaNet.Core;

/// <summary>Ajan, sunucu ve panel arasındaki tek JSON ayarı kaynağı.</summary>
public static class SahaNetJson
{
    public static readonly JsonSerializerOptions Options = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            // Türkçe karakterler \u0131 diye kaçırılmasın; HTML'e duyarlı karakterler yine kaçırılır
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        };
        // Sayısal enum değerleri kabul edilmez; tanımsız enum Diagnoser'a ulaşmasın.
        options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
        return options;
    }
}
