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
        /// Allows the gml_default GMIDL attribute, which puts hand-written GML into the generated wrapper. Off by
        /// default. It's GameMaker-only: other generators don't support it, extgen doesn't check the GML it adds, and
        /// it's rejected when an Android, iOS or tvOS target is enabled.
        /// </summary>
        [JsonPropertyName("allowGmlAttributes")]
        public bool AllowGmlAttributes { get; set; }
    }
}
