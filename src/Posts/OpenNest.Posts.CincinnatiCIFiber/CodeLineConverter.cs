using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenNest.Posts.CincinnatiCIFiber
{
    /// <summary>
    /// Saves a code entered by name as the whole line it posts, and loads that line as the name.
    /// OpenNest 0.9.0 and earlier may share the settings, and they write the saved text as it is.
    /// </summary>
    internal sealed class CodeLineConverter : JsonConverter<string>
    {
        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            CIFiberPostConfig.CodeName(reader.GetString());

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
            writer.WriteStringValue(CIFiberPostConfig.CodeLine(value));
    }
}
