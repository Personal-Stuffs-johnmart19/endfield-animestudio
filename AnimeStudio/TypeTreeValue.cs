#nullable enable
using System;
using System.Collections.Generic;
using System.IO;

namespace AnimeStudio
{
    public enum TypeTreeValueKind
    {
        Scalar,
        String,
        Bytes,
        Array,
        Class,
    }

    /// <summary>
    /// One field read through a serialized type tree, keeping the node's type name and serialized version, which the
    /// plain <see cref="TypeTreeHelper.ReadType"/> dictionaries drop. Maps are arrays of <c>pair</c> classes.
    /// </summary>
    public sealed class TypeTreeValue
    {
        public TypeTreeValue(string name, string type, int version, TypeTreeValueKind kind, object? value, List<TypeTreeValue>? children)
        {
            Name = name;
            Type = type;
            Version = version;
            Kind = kind;
            Value = value;
            Children = children ?? EmptyChildren;
        }

        private static readonly List<TypeTreeValue> EmptyChildren = new();

        public string Name { get; }
        public string Type { get; }
        public int Version { get; }
        public TypeTreeValueKind Kind { get; }
        /// <summary>The scalar (boxed primitive), string, or byte[] of a Bytes value; null for arrays and classes.</summary>
        public object? Value { get; set; }
        /// <summary>Array elements, or class fields in serialized order.</summary>
        public List<TypeTreeValue> Children { get; }

        public TypeTreeValue? this[string field] => Children.Find(c => c.Name == field);

        /// <summary>A PPtr: a class with exactly m_FileID and m_PathID.</summary>
        public bool IsPPtr => Kind == TypeTreeValueKind.Class && Children.Count == 2 &&
            Children[0].Name == "m_FileID" && Children[1].Name == "m_PathID";

        public long AsInt64() => Convert.ToInt64(Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    public static partial class TypeTreeHelper
    {
        /// <summary>Reads an object through its type tree, keeping node types and versions.</summary>
        public static TypeTreeValue ReadTypedTree(TypeTree tree, ObjectReader reader)
        {
            var nodes = SerializedNodes(tree, reader, out var collisionBranch);
            reader.Reset();
            var fields = new List<TypeTreeValue>();
            for (var i = 1; i < nodes.Count; i++)
                fields.Add(ReadTypedValue(nodes, reader, ref i));
            CheckCollisionBranchSize(reader, collisionBranch);
            var read = reader.Position - reader.byteStart;
            if (read != reader.byteSize)
                throw new InvalidDataException($"The type tree of {nodes[0].m_Type} (PathID {reader.m_PathID}) read {read} bytes; the object has {reader.byteSize}.");
            return new TypeTreeValue(nodes[0].m_Name, nodes[0].m_Type, nodes[0].m_Version, TypeTreeValueKind.Class, null, fields);
        }

        /// <summary>
        /// The top-level fields that read cleanly, stopping at the first one that fails (for example a managed reference
        /// registry whose payload the type tree does not describe).
        /// </summary>
        public static TypeTreeValue ReadTypedTreePartial(TypeTree tree, ObjectReader reader)
        {
            var nodes = tree.m_Nodes;
            reader.Reset();
            var fields = new List<TypeTreeValue>();
            for (var i = 1; i < nodes.Count; i++)
            {
                try
                {
                    fields.Add(ReadTypedValue(nodes, reader, ref i));
                }
                catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException or OverflowException)
                {
                    break;
                }
            }
            return new TypeTreeValue(nodes[0].m_Name, nodes[0].m_Type, nodes[0].m_Version, TypeTreeValueKind.Class, null, fields);
        }

        private static TypeTreeValue ReadTypedValue(List<TypeTreeNode> nodes, EndianBinaryReader reader, ref int i)
        {
            var node = nodes[i];
            var align = (node.m_MetaFlag & 0x4000) != 0;
            TypeTreeValue result;
            switch (node.m_Type)
            {
                case "SInt8": result = Scalar(node, reader.ReadSByte()); break;
                case "UInt8": result = Scalar(node, reader.ReadByte()); break;
                case "char": result = Scalar(node, BitConverter.ToChar(reader.ReadBytes(2), 0)); break;
                case "short":
                case "SInt16": result = Scalar(node, reader.ReadInt16()); break;
                case "UInt16":
                case "unsigned short": result = Scalar(node, reader.ReadUInt16()); break;
                case "int":
                case "SInt32": result = Scalar(node, reader.ReadInt32()); break;
                case "UInt32":
                case "unsigned int":
                case "Type*": result = Scalar(node, reader.ReadUInt32()); break;
                case "long long":
                case "SInt64": result = Scalar(node, reader.ReadInt64()); break;
                case "UInt64":
                case "unsigned long long":
                case "FileSize": result = Scalar(node, reader.ReadUInt64()); break;
                case "float": result = Scalar(node, reader.ReadSingle()); break;
                case "double": result = Scalar(node, reader.ReadDouble()); break;
                case "bool": result = Scalar(node, reader.ReadBoolean()); break;
                case "string":
                    result = new TypeTreeValue(node.m_Name, node.m_Type, node.m_Version, TypeTreeValueKind.String, reader.ReadAlignedString(), null);
                    i += GetNodes(nodes, i).Count - 1;
                    break;
                case "TypelessData":
                    {
                        var size = reader.ReadInt32Count(fieldName: $"{node.m_Name} TypelessData size");
                        result = new TypeTreeValue(node.m_Name, node.m_Type, node.m_Version, TypeTreeValueKind.Bytes, reader.ReadBytes(size), null);
                        i += 2;
                        break;
                    }
                case "map":
                    {
                        if ((nodes[i + 1].m_MetaFlag & 0x4000) != 0)
                            align = true;
                        var map = GetNodes(nodes, i);
                        i += map.Count - 1;
                        var pair = map.GetRange(3, map.Count - 3);
                        var size = reader.ReadInt32Count(fieldName: $"{node.m_Name} map size");
                        var items = new List<TypeTreeValue>(size);
                        for (var j = 0; j < size; j++)
                        {
                            var index = 0;
                            items.Add(ReadTypedValue(pair, reader, ref index));
                        }
                        result = new TypeTreeValue(node.m_Name, node.m_Type, node.m_Version, TypeTreeValueKind.Array, null, items);
                        break;
                    }
                default:
                    if (i < nodes.Count - 1 && nodes[i + 1].m_Type == "Array")
                    {
                        if ((nodes[i + 1].m_MetaFlag & 0x4000) != 0)
                            align = true;
                        var vector = GetNodes(nodes, i);
                        i += vector.Count - 1;
                        var size = reader.ReadInt32Count(fieldName: $"{node.m_Name} array size");
                        if (vector.Count == 4 && vector[3].m_Type is "UInt8" or "SInt8")
                        {
                            result = new TypeTreeValue(node.m_Name, node.m_Type, node.m_Version, TypeTreeValueKind.Bytes, reader.ReadBytes(size), null);
                            break;
                        }
                        var elements = new List<TypeTreeValue>(Math.Min(size, 1 << 16));
                        for (var j = 0; j < size; j++)
                        {
                            var index = 3;
                            elements.Add(ReadTypedValue(vector, reader, ref index));
                        }
                        result = new TypeTreeValue(node.m_Name, node.m_Type, node.m_Version, TypeTreeValueKind.Array, null, elements);
                    }
                    else
                    {
                        var members = GetNodes(nodes, i);
                        i += members.Count - 1;
                        var fields = new List<TypeTreeValue>();
                        for (var j = 1; j < members.Count; j++)
                            fields.Add(ReadTypedValue(members, reader, ref j));
                        result = new TypeTreeValue(node.m_Name, node.m_Type, node.m_Version, TypeTreeValueKind.Class, null, fields);
                    }
                    break;
            }
            if (align)
                reader.AlignStream();
            return result;
        }

        private static TypeTreeValue Scalar(TypeTreeNode node, object value) =>
            new(node.m_Name, node.m_Type, node.m_Version, TypeTreeValueKind.Scalar, value, null);
    }
}
