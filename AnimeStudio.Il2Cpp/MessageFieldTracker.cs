using System;
using System.Collections.Generic;
using Iced.Intel;

namespace AnimeStudio.Il2Cpp
{
    /// <summary>
    /// Follows protocol message objects through the registers of one compiled body and reports the instance fields it
    /// writes or reads directly (accessors the compiler inlined into plain loads and stores). A register holds a
    /// message after a call that allocates one (<c>ProtoBufFactory.Allocate&lt;Proto.M&gt;</c>: a call to its generic
    /// instance, or the call after its method reference is loaded) and, at entry, a parameter declared as a message.
    /// Copies between registers carry it; any other write to the register, or a call for the volatile ones, drops it.
    /// Flow is followed linearly (branches are not split), so the result is evidence, not proof.
    /// </summary>
    public sealed class MessageFieldTracker
    {
        public readonly record struct Access(long Instruction, string Type, string Field, bool Write);

        private static readonly Register[] Volatile = { Register.RAX, Register.RCX, Register.RDX, Register.R8, Register.R9, Register.R10, Register.R11 };
        private static readonly Register[] StaticArguments = { Register.RCX, Register.RDX, Register.R8, Register.R9 };

        private readonly IReadOnlyDictionary<string, IReadOnlyDictionary<int, string>> _fields;
        private readonly Dictionary<Register, string> _held = new();
        // Register states saved at forward branches, by target: where the fallthrough is dead (after int3, ret or an
        // unconditional jump, such as a throw helper on a null check) the target continues from the branch's state.
        private readonly Dictionary<ulong, Dictionary<Register, string>> _saved = new();
        private readonly InstructionInfoFactory _info = new();
        private bool _fallthrough = true;
        private string? _pending;
        private ulong _start;

        /// <param name="fields">Per message type name, its instance fields by object offset.</param>
        public MessageFieldTracker(IReadOnlyDictionary<string, IReadOnlyDictionary<int, string>> fields) => _fields = fields;

        /// <summary>Whether a register currently holds a message (or an allocation is pending).</summary>
        public bool Active => _held.Count > 0 || _pending != null || _saved.Count > 0;

        /// <summary>Starts a body. <paramref name="parameters"/> are the message types of its arguments in order (null for others).</summary>
        public void Begin(ulong start, bool isStatic, IReadOnlyList<string?> parameters)
        {
            _start = start;
            _held.Clear();
            _saved.Clear();
            _fallthrough = true;
            _pending = null;
            var first = isStatic ? 0 : 1;
            for (var i = 0; i < parameters.Count && first + i < StaticArguments.Length; i++)
                if (parameters[i] is { } type && _fields.ContainsKey(type))
                    _held[StaticArguments[first + i]] = type;
        }

        /// <summary>A metadata cell the instruction reads: an Allocate&lt;Proto.M&gt; method reference makes the next call return an M.</summary>
        public void AllocationReference(string message)
        {
            if (_fields.ContainsKey(message))
                _pending = message;
        }

        /// <summary>Observes one instruction; <paramref name="allocates"/> is the message a direct call target allocates.</summary>
        public void Observe(in Instruction instruction, string? allocates, List<Access> accesses)
        {
            if (_saved.Remove(instruction.IP, out var saved))
            {
                if (!_fallthrough)
                    _held.Clear();
                foreach (var (register, type) in saved)
                    _held.TryAdd(register, type);
            }
            var flow = instruction.FlowControl;
            _fallthrough = flow is not (FlowControl.Return or FlowControl.UnconditionalBranch or FlowControl.IndirectBranch or FlowControl.Interrupt);
            if (flow == FlowControl.ConditionalBranch && _held.Count > 0 && instruction.NearBranchTarget > instruction.IP)
            {
                if (!_saved.TryGetValue(instruction.NearBranchTarget, out var state))
                    _saved[instruction.NearBranchTarget] = state = new Dictionary<Register, string>();
                foreach (var (register, type) in _held)
                    state.TryAdd(register, type);
            }
            if (flow is FlowControl.Call or FlowControl.IndirectCall)
            {
                var returned = allocates != null && _fields.ContainsKey(allocates) ? allocates : _pending;
                foreach (var register in Volatile)
                    _held.Remove(register);
                _pending = null;
                if (returned != null)
                    _held[Register.RAX] = returned;
                return;
            }
            if (_held.Count == 0)
                return;
            var info = _info.GetInfo(instruction);
            foreach (var memory in info.GetUsedMemory())
            {
                if (memory.Index != Register.None || memory.Base == Register.None || memory.Base == Register.RIP)
                    continue;
                if (!_held.TryGetValue(memory.Base.GetFullRegister(), out var type) || !_fields[type].TryGetValue((int)(long)memory.Displacement, out var field))
                    continue;
                var write = memory.Access is OpAccess.Write or OpAccess.ReadWrite or OpAccess.CondWrite or OpAccess.ReadCondWrite;
                if (write || memory.Access is OpAccess.Read or OpAccess.CondRead)
                    accesses.Add(new Access((long)(instruction.IP - _start), type, field, write));
            }
            // A register-to-register copy carries the message; any other write to a register drops what it held.
            if (instruction.Mnemonic == Mnemonic.Mov && instruction.OpCount == 2 && instruction.Op0Kind == OpKind.Register && instruction.Op1Kind == OpKind.Register
                && instruction.Op0Register.GetSize() == 8)
            {
                var target = instruction.Op0Register.GetFullRegister();
                if (_held.TryGetValue(instruction.Op1Register.GetFullRegister(), out var copied))
                    _held[target] = copied;
                else
                    _held.Remove(target);
                return;
            }
            foreach (var used in info.GetUsedRegisters())
                if (used.Access is OpAccess.Write or OpAccess.ReadWrite or OpAccess.CondWrite or OpAccess.ReadCondWrite)
                    _held.Remove(used.Register.GetFullRegister());
        }
    }
}
