namespace LibCpp2IL.Metadata;

/// <summary>
/// Record layout of the metadata type definition table.
/// </summary>
public enum Il2CppTypeDefinitionLayout
{
    /// <summary>The layout Unity's il2cpp writes for the metadata version.</summary>
    Standard,

    /// <summary>Arknights: Endfield's reordered 92-byte v29 record.</summary>
    EndfieldV29,
}
