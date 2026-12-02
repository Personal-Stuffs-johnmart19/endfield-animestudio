using System;
using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Il2Cpp;
using Iced.Intel;

/// <summary>Message objects are followed through registers, branches over throw helpers and copies (hand-assembled x64).</summary>
internal static class MessageFieldTrackerTests
{
    public static void Run()
    {
        var fields = new Dictionary<string, IReadOnlyDictionary<int, string>>
        {
            ["CS_X"] = new Dictionary<int, string> { [0x18] = "MissionId", [0x20] = "Other" },
            ["SC_Y"] = new Dictionary<int, string> { [0x18] = "Value" },
        };
        const ulong Start = 0x1000, Allocator = 0x2000;
        byte[] code =
        [
            0xE8, 0xFB, 0x0F, 0x00, 0x00, // 0x00 call Allocator (returns CS_X)
            0x49, 0x89, 0xC2,             // 0x05 mov r10, rax
            0x48, 0x85, 0xC0,             // 0x08 test rax, rax
            0x75, 0x06,                   // 0x0B jne 0x13 (over the throw helper)
            0xE8, 0x00, 0x00, 0x00, 0x00, // 0x0D call (throw helper: clears volatile registers on the dead path)
            0xCC,                         // 0x12 int3
            0x48, 0x89, 0x58, 0x18,       // 0x13 mov [rax+0x18], rbx   -> write MissionId
            0x49, 0x8B, 0x4A, 0x20,       // 0x17 mov rcx, [r10+0x20]   -> read Other
            0x41, 0xBA, 0x05, 0x00, 0x00, 0x00, // 0x1B mov r10d, 5    -> r10 no longer holds it
            0x49, 0x8B, 0x52, 0x18,       // 0x21 mov rdx, [r10+0x18]   -> nothing
            0x48, 0x8B, 0x42, 0x18,       // 0x25 mov rax, [rdx+0x18]   -> rdx was overwritten: nothing
            0xC3,                         // 0x29 ret
        ];
        var found = Trace(fields, code, Start, isStatic: true, Array.Empty<string?>(), new Dictionary<ulong, string> { [Allocator] = "CS_X" });
        Check(found == "19:CS_X.MissionId:w;23:CS_X.Other:r", "allocation " + found);

        // An instance method's message parameter arrives in rdx (rcx is this).
        byte[] handler = [0x48, 0x8B, 0x42, 0x18, 0xC3]; // mov rax, [rdx+0x18]; ret
        found = Trace(fields, handler, Start, isStatic: false, new string?[] { "SC_Y" }, new Dictionary<ulong, string>());
        Check(found == "0:SC_Y.Value:r", "parameter " + found);
    }

    private static string Trace(Dictionary<string, IReadOnlyDictionary<int, string>> fields, byte[] code, ulong start, bool isStatic, string?[] parameters,
        Dictionary<ulong, string> allocators)
    {
        var tracker = new MessageFieldTracker(fields);
        tracker.Begin(start, isStatic, parameters);
        var decoder = Decoder.Create(64, new ByteArrayCodeReader(code), start);
        var accesses = new List<MessageFieldTracker.Access>();
        var all = new List<MessageFieldTracker.Access>();
        while (decoder.IP < start + (ulong)code.Length)
        {
            var instruction = decoder.Decode();
            string? allocates = null;
            if (instruction.FlowControl == FlowControl.Call)
                allocators.TryGetValue(instruction.NearBranchTarget, out allocates);
            accesses.Clear();
            tracker.Observe(instruction, allocates, accesses);
            all.AddRange(accesses);
        }
        return string.Join(";", all.Select(a => $"{a.Instruction}:{a.Type}.{a.Field}:{(a.Write ? "w" : "r")}"));
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("Message field tracker: " + message);
    }
}
