using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AnimeStudio.Il2Cpp;

/// <summary>A synthetic InjectFix patch built by hand: tables, target matching, reachability, listings and errors.</summary>
internal static class IFixPatchDecoderTests
{
    private sealed class Symbols : IIFixSymbols
    {
        private static readonly Dictionary<int, string> Opcodes = new() { [7] = "StackSpace", [3] = "Call", [9] = "CallExtern", [5] = "Ldstr", [11] = "Ret", [12] = "Br" };

        public string? OpcodeName(int code) => Opcodes.TryGetValue(code, out var name) ? name : null;

        public int? InterfaceMethodCount(string interfaceType) => null;

        public IReadOnlyList<IFixNativeMethod> Methods(string typeName, string name, int parameterCount) => typeName == "Game.Brain" && name == "Tick"
            ? new[]
            {
                new IFixNativeMethod("Game.Brain", "Tick", new[] { "Game.Context&" }, 0x1000, 1, "Game"),
                new IFixNativeMethod("Game.Brain", "Tick", new[] { "Game.Context" }, 0x2000, 2, "Game"),
            }.Where(m => m.ParameterTypes.Count == parameterCount).ToList()
            : Array.Empty<IFixNativeMethod>();
    }

    public static void Run()
    {
        var payload = Build();
        var result = IFixPatchDecoder.Decode(payload, "Game.patch.bytes", new Symbols());
        Expect(result.Complete, $"the synthetic patch decodes ({result.Error} at {result.ErrorOffset})");
        Expect(result.VmMethods.Count == 2 && result.VmMethods[0].Instructions.Select(i => i.Opcode).SequenceEqual(new[] { "StackSpace", "Call", "CallExtern", "Ldstr", "Ret" }),
            "VM instructions take this build's opcode names");
        Expect(result.VmMethods[1].ExceptionHandlers.Count == 1 && result.VmMethods[1].ExceptionHandlers[0].SequenceEqual(new[] { 1, 2, 3, 4, 5, 6 }), "exception handlers keep their six values");
        Expect(result.ExternalMethods.Single().Name == "Log" && result.Strings.Single() == "héllo" && result.Fields.Single().Name == "count", "external methods, UTF-8 strings and fields are read");
        var target = result.Targets.Single();
        Expect(target.NativeMatch?.Rva == 0x1000, "a by-ref parameter matches only the by-ref overload");
        Expect(target.ReachableVmMethods.SequenceEqual(new[] { 0, 1 }) && target.ExternalCallSites.Single().Name == "Log", "the target reaches the VM methods it calls and records its external calls");
        var listing = IFixPatchDecoder.Listing(result, result.VmMethods[0]);
        Expect(listing.Contains("vm_method=1 argc=0") && listing.Contains("Game.Debug.Log argc=1") && listing.Contains("\"héllo\""), "listings resolve callees and strings");

        var truncated = IFixPatchDecoder.Decode(payload[..^3], "Game.patch.bytes", new Symbols());
        Expect(!truncated.Complete && truncated.Error != null, "a truncated patch is reported, not decoded");
        var wrongMagic = (byte[])payload.Clone();
        wrongMagic[IFixPatchDecoder.PayloadOffset] ^= 0xFF;
        Expect(IFixPatchDecoder.Decode(wrongMagic, "x", new Symbols()).Error?.Contains("magic") == true, "a wrong magic is reported");
        Console.WriteLine("iFix patch decoder tests passed.");
    }

    private static byte[] Build()
    {
        var stream = new MemoryStream();
        var w = new BinaryWriter(stream, Encoding.UTF8);
        w.Write(new byte[IFixPatchDecoder.PayloadOffset]);
        w.Write(IFixPatchDecoder.Magic);
        w.Write("IFix.Bridge, Game");
        // External types: 0 owner, 1 by-ref parameter, 2 logger.
        w.Write(3);
        w.Write("Game.Brain, Game, Version=0.0.0.0");
        w.Write("Game.Context&, Game, Version=0.0.0.0");
        w.Write("Game.Debug, Game");
        // VM methods: 0 calls 1 and Log; 1 returns, with one exception handler.
        w.Write(2);
        w.Write(5);
        foreach (var (code, operand) in new[] { (7, 0), (3, 1), (9, 1 << 16), (5, 0), (11, 0) })
        {
            w.Write(code);
            w.Write(operand);
        }
        w.Write(0);
        w.Write(1);
        w.Write(11);
        w.Write(0);
        w.Write(1);
        foreach (var value in new[] { 1, 2, 3, 4, 5, 6 })
            w.Write(value);
        // External methods: Game.Debug.Log(string).
        w.Write(1);
        w.Write(false);
        w.Write(2);
        w.Write("Log");
        w.Write(1);
        w.Write(2);
        w.Write(1);
        w.Write("héllo");
        // Fields: an existing field, then no static fields or anonymous storeys.
        w.Write(1);
        w.Write(false);
        w.Write(0);
        w.Write("count");
        w.Write(0);
        w.Write(0);
        w.Write("IFix.Wrappers, Game");
        w.Write(", Game");
        // Patch target: Game.Brain.Tick(ref Game.Context) -> VM method 0.
        w.Write(1);
        w.Write(false);
        w.Write(0);
        w.Write("Tick");
        w.Write(1);
        w.Write(1);
        w.Write(0);
        w.Write(0);
        w.Flush();
        return stream.ToArray();
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new InvalidDataException("iFix: " + message);
    }
}
