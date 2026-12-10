using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

#pragma warning disable IDE0130
namespace EternalHall {
#pragma warning restore IDE0130

    // How the mod's save files (the island registry beside the world, the client's state) are read and written.
    //
    // OmitDefaults compares against default(T), not against a field's initializer: a field initialized to true
    // that is set to false is left out, and reads back as true. Give such a field [DefaultValue(true)].
    internal static class YamlFormat {
        internal static readonly ISerializer Serializer = new SerializerBuilder()
            // Without this an object reused by reference is written as &a1 / *a1 anchors.
            .DisableAliases()
            .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitDefaults)
            .WithNamingConvention(PascalCaseNamingConvention.Instance)
            .WithTypeConverter(new TolerantEnumConverter())
            .Build();

        // Unknown keys are skipped and an unknown enum value falls back with a warning, so one bad entry costs that
        // entry rather than the whole file.
        internal static readonly IDeserializer Deserializer = new DeserializerBuilder()
            .WithCaseInsensitivePropertyMatching()
            .IgnoreUnmatchedProperties()
            .WithTypeConverter(new TolerantEnumConverter())
            .Build();
    }
}
