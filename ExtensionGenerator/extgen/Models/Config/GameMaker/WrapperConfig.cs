using System.Text.Json.Serialization;

namespace extgen.Models.Config.GameMaker
{
    public sealed class WrapperConfig : IGeneratorConfig
    {

        [JsonPropertyName("enabled")]
        public bool Enabled { get; set; } = true;

        [JsonPropertyName("outputFile")]
        public string Output { get; set; } = "./api.gml";

        /// <summary>
        /// Allows the gml_default and gml_transform GMIDL attributes, which put hand-written GML into the generated
        /// wrapper. Off by default. They're GameMaker-only: other generators don't support them, extgen doesn't check
        /// the GML they add, and they're rejected when an Android, iOS or tvOS target is enabled.
        /// </summary>
        [JsonPropertyName("allowGmlAttributes")]
        public bool AllowGmlAttributes { get; set; }
    }
}
