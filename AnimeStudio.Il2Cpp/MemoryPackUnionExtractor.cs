using System;
using System.Collections.Generic;
using System.Linq;
using Cpp2IL.Core.ISIL;
using Cpp2IL.Core.Model.Contexts;

namespace AnimeStudio.Il2Cpp
{
    /// <summary>
    /// Recovers the union tag tables of MemoryPack mirror formatters. A union formatter's static constructor fills
    /// Dictionary&lt;Type, ushort&gt; __typeToTag with one Add(typeof(concrete), tag) per case; that table is the one
    /// Serialize uses, so it is complete. Cpp2IL's ISIL resolves the typeof operands and tag immediates.
    /// </summary>
    public static class MemoryPackUnionExtractor
    {
        /// <summary>
        /// The largest union constructors (ActionBase, PureGetter) register thousands of cases in 60-90 KB of code,
        /// above Cpp2IL's default 30 KB analysis cap; they are analyzed with this cap instead.
        /// </summary>
        public const int MaxConstructorBytes = 1 << 20;

        public static void Extract(ApplicationAnalysisContext context, MemoryPackSchema schema)
        {
            var previousCap = MethodAnalysisContext.MaxMethodSizeBytes;
            MethodAnalysisContext.MaxMethodSizeBytes = MaxConstructorBytes;
            try
            {
                ExtractAll(context, schema);
                InferByElimination(schema);
            }
            finally
            {
                MethodAnalysisContext.MaxMethodSizeBytes = previousCap;
            }
        }

        private static void ExtractAll(ApplicationAnalysisContext context, MemoryPackSchema schema)
        {
            foreach (var mirrorType in context.AllTypes.Where(t => t.DeclaringType == null && schema.Mirrors.ContainsKey(TypeNames.Of(t))))
            {
                var mirrorName = TypeNames.Of(mirrorType);
                foreach (var formatter in mirrorType.NestedTypes.Where(n => n.Name.EndsWith("Formatter", StringComparison.Ordinal)))
                {
                    var cctor = formatter.Methods.FirstOrDefault(m => m.Name == ".cctor");
                    if (cctor == null || cctor.UnderlyingPointer == 0)
                        continue;

                    List<Instruction> isil;
                    try
                    {
                        cctor.Analyze();
                        isil = cctor.ConvertedIsil;
                    }
                    catch (Exception e)
                    {
                        schema.Warnings.Add($"union {mirrorName}: ISIL analysis of {formatter.Name}..cctor failed: {e.GetType().Name}: {e.Message}");
                        continue;
                    }

                    var table = ReadTypeToTag(isil, out var problem);
                    cctor.ReleaseAnalysisData();
                    if (problem != null)
                        schema.Warnings.Add($"union {mirrorName}: {problem}");
                    if (table.Count > 0)
                        schema.Unions[mirrorName] = table;
                }
            }
        }

        /// <summary>
        /// When a table has exactly one missing tag below its maximum and exactly one subclass mirror of the base is
        /// unassigned, that subclass is the missing tag (the corpus's elimination pass). Recorded as a warning.
        /// </summary>
        internal static void InferByElimination(MemoryPackSchema schema)
        {
            var children = schema.Mirrors.Where(m => m.Value.Parent != null).GroupBy(m => m.Value.Parent!, m => m.Key).ToDictionary(g => g.Key, g => g.ToHashSet(StringComparer.Ordinal));
            foreach (var (baseMirror, table) in schema.Unions)
            {
                var gaps = Enumerable.Range(0, table.Keys.Max() + 1).Where(t => !table.ContainsKey(t)).ToList();
                var free = children.TryGetValue(baseMirror, out var c) ? c.Where(x => !table.ContainsValue(x)).ToList() : new List<string>();
                if (gaps.Count == 1 && free.Count == 1)
                {
                    table[gaps[0]] = free[0];
                    schema.Warnings.Add($"union {baseMirror}: tag {gaps[0]} inferred by elimination as {free[0]}");
                }
            }
        }

        /// <summary>
        /// Pairs each Type.GetTypeFromHandle(typeof(X)) result with the Dictionary.Add call that stores it. In the
        /// longest constructors Cpp2IL attributes some GetTypeFromHandle calls to the neighbouring Add call site, so a
        /// typeof operand seen on any other call also becomes the pending key for the next Add, as in the corpus
        /// (build-memorypack-unions.py, constructor pass).
        /// </summary>
        internal static SortedDictionary<int, string> ReadTypeToTag(IReadOnlyList<Instruction> isil, out string? problem)
        {
            problem = null;
            var types = new Dictionary<string, string>(StringComparer.Ordinal);
            var table = new SortedDictionary<int, string>();
            string? pending = null;
            foreach (var instruction in isil)
            {
                if (!instruction.IsCall)
                    continue;
                var operands = instruction.Operands;
                if (operands.Count < 1 || operands[0] is not MethodAnalysisContext target)
                    continue;

                if (target.Name == "GetTypeFromHandle" && instruction.OpCode == OpCode.Call && operands.Count >= 3
                    && operands[1] is LocalVariable result && operands[2] is TypeAnalysisContext handle)
                {
                    pending = types[result.Name] = TypeNames.Of(handle);
                    continue;
                }

                // Add(dictionary, key, tag) is CallVoid, or Call with a result operand first; the key and tag are
                // always the last two operands.
                if (target.Name == "Add" && target.DeclaringType?.Name.StartsWith("Dictionary", StringComparison.Ordinal) == true && operands.Count >= 4
                    && operands[operands.Count - 1] is Immediate tag && operands[operands.Count - 2] is LocalVariable key)
                {
                    var concrete = types.TryGetValue(key.Name, out var known) ? known : pending;
                    if (concrete == null)
                    {
                        problem = $"tag {tag.Value} is added with no preceding typeof";
                        continue;
                    }
                    if (table.TryGetValue((int)tag.Value, out var existing) && existing != concrete)
                        problem = $"tag {tag.Value} names both {existing} and {concrete}";
                    table[(int)tag.Value] = concrete;
                    pending = null;
                    continue;
                }

                for (var i = 1; i < operands.Count; i++)
                {
                    if (operands[i] is TypeAnalysisContext type && type.Namespace == MemoryPackSchema.MirrorNamespace)
                        pending = TypeNames.Of(type);
                }
            }
            return table;
        }
    }
}
