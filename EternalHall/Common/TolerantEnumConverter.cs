using System;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;

#pragma warning disable IDE0130
namespace EternalHall {
#pragma warning restore IDE0130

    // Reads an enum value it does not know as the enum's zero member, with a warning. IgnoreUnmatchedProperties only
    // covers unknown keys: without this, one unknown value (a biome another mod added, then removed) throws out of the
    // deserializer and loses the whole file.
    internal class TolerantEnumConverter : IYamlTypeConverter {
        public bool Accepts(Type type) {
            return type != null && type.IsEnum;
        }

        public object ReadYaml(IParser parser, Type type, ObjectDeserializer rootDeserializer) {
            Scalar scalar = parser.Consume<Scalar>();
            string raw = scalar.Value;

            if (string.IsNullOrWhiteSpace(raw) == false) {
                try {
                    // net48 has no non-generic Enum.TryParse. Enum.Parse also reads a comma-separated flags list.
                    return Enum.Parse(type, raw.Trim(), true);
                } catch (Exception) {
                }
            }

            object fallback = Activator.CreateInstance(type);
            Logger.LogWarning($"line {scalar.Start.Line}: '{raw}' is not a valid {type.Name}. Using {fallback}. " +
                $"Valid values: {string.Join(", ", Enum.GetNames(type))}.");
            return fallback;
        }

        public void WriteYaml(IEmitter emitter, object value, Type type, ObjectSerializer serializer) {
            emitter.Emit(new Scalar(value == null ? "" : value.ToString()));
        }
    }
}
