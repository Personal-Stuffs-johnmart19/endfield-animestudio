using System;
using System.Text;
using System.Text.Json;

namespace AnimeStudio.CLI
{
    internal static class EndfieldTextAssetJson
    {
        private static readonly UTF8Encoding StrictUtf8 = new(false, true);
        private static readonly Encoding StrictGbk = CodePagesEncodingProvider.Instance.GetEncoding(
            936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

        internal static bool TryDecodeFactoryData(byte[] script, out string json)
        {
            json = null;
            try
            {
                StrictUtf8.GetCharCount(script);
                return false;
            }
            catch (DecoderFallbackException)
            {
                // The shipped factory_data uses GBK for its localized names.
            }

            try
            {
                var candidate = StrictGbk.GetString(script);
                if (!script.AsSpan().SequenceEqual(StrictGbk.GetBytes(candidate)))
                    return false;

                using var parsed = JsonDocument.Parse(candidate);
                if (parsed.RootElement.ValueKind != JsonValueKind.Object)
                    return false;

                json = candidate;
                return true;
            }
            catch (Exception error) when (error is DecoderFallbackException or EncoderFallbackException or JsonException)
            {
                return false;
            }
        }
    }
}
