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
    /// <para>A read loaded into a register is classified by what follows it (<see cref="Access.Check"/>): <c>checked</c> when
    /// it is compared with null before use and the null path continues, <c>throws</c> when the null path is a throw stub
    /// (a call followed by int3, nop or ud2, or int3 itself), <c>unchecked</c> when it is dereferenced first, <c>unused</c>
    /// when neither happens before the register is reused (passed on, stored or overwritten). A <c>cmp [message+offset], 0</c>
    /// classifies like a test. Writes have no check.</para>
    /// </summary>
    public sealed class MessageFieldTracker
    {
        public readonly record struct Access(long Instruction, string Type, string Field, bool Write, string? Check = null);

        /// <summary>Instructions after a load within which a null test or dereference still classifies it.</summary>
        private const int CheckWindow = 8;

        private static readonly Register[] Volatile = { Register.RAX, Register.RCX, Register.RDX, Register.R8, Register.R9, Register.R10, Register.R11 };
        private static readonly Register[] StaticArguments = { Register.RCX, Register.RDX, Register.R8, Register.R9 };

        private readonly IReadOnlyDictionary<string, IReadOnlyDictionary<int, string>> _fields;
        private readonly Dictionary<Register, string> _held = new();
        // Register states saved at forward branches, by target: where the fallthrough is dead (after int3, ret or an
        // unconditional jump, such as a throw helper on a null check) the target continues from the branch's state.
        private readonly Dictionary<ulong, Dictionary<Register, string>> _saved = new();
        private readonly InstructionInfoFactory _info = new();
        private bool _fallthrough = true;
        // Reads loaded into a register, waiting for a test or dereference (with the instruction count when loaded).
        private readonly Dictionary<Register, (Access Read, int Loaded)> _loaded = new();
        // A read just tested for null, waiting for the branch that takes its null path.
        private Access? _tested;
        // Reads whose null path starts at an address, and reads whose null path is a call (decided by what follows it).
        private readonly Dictionary<ulong, List<Access>> _nullPaths = new();
        private List<Access>? _nullCall;
        private int _count;
        private string? _pending;
        private ulong _start;

        /// <param name="fields">Per message type name, its instance fields by object offset.</param>
        public MessageFieldTracker(IReadOnlyDictionary<string, IReadOnlyDictionary<int, string>> fields) => _fields = fields;

        /// <summary>Whether a register currently holds a message (or an allocation is pending).</summary>
        public bool Active => _held.Count > 0 || _pending != null || _saved.Count > 0 || _loaded.Count > 0 || _tested != null || _nullPaths.Count > 0 || _nullCall != null;

        /// <summary>Starts a body. <paramref name="parameters"/> are the message types of its arguments in order (null for others).</summary>
        public void Begin(ulong start, bool isStatic, IReadOnlyList<string?> parameters)
        {
            _start = start;
            _held.Clear();
            _loaded.Clear();
            _tested = null;
            _nullPaths.Clear();
            _nullCall = null;
            _count = 0;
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
            TrackNull(instruction, accesses);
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
                var access = new Access((long)(instruction.IP - _start), type, field, write);
                if (write)
                    accesses.Add(access);
                else if (memory.Access is OpAccess.Read or OpAccess.CondRead)
                {
                    if (instruction.Mnemonic == Mnemonic.Mov && instruction.Op0Kind == OpKind.Register && instruction.Op0Register.GetSize() == 8)
                        _loaded[instruction.Op0Register.GetFullRegister()] = (access, _count);
                    else if (instruction.Mnemonic == Mnemonic.Cmp && instruction.Op1Kind is OpKind.Immediate8to64 or OpKind.Immediate32to64
                        && instruction.GetImmediate(1) == 0)
                        _tested = access;
                    else
                        accesses.Add(access with { Check = "unused" });
                }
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
            /// <summary>Ends a body: reads still waiting are classified (a null path never reached counts as checked).</summary>
        public void End(List<Access> accesses)
        {
            Flush(accesses, _ => true);
            if (_tested is { } tested)
                accesses.Add(tested with { Check = "checked" });
            foreach (var reads in _nullPaths.Values)
                foreach (var read in reads)
                    accesses.Add(read with { Check = "checked" });
            if (_nullCall != null)
                foreach (var read in _nullCall)
                    accesses.Add(read with { Check = "throws" });
            _tested = null;
            _nullPaths.Clear();
            _nullCall = null;
        }

        private void TrackNull(in Instruction instruction, List<Access> accesses)
        {
            _count++;
            var mnemonic = instruction.Mnemonic;
            var stub = mnemonic is Mnemonic.Int3 or Mnemonic.Ud2;
            if (_nullCall != null)
            {
                foreach (var read in _nullCall)
                    accesses.Add(read with { Check = stub || mnemonic == Mnemonic.Nop ? "throws" : "checked" });
                _nullCall = null;
            }
            if (_nullPaths.Remove(instruction.IP, out var paths))
            {
                if (instruction.FlowControl == FlowControl.Call)
                    _nullCall = paths;
                else
                    foreach (var read in paths)
                        accesses.Add(read with { Check = stub ? "throws" : "checked" });
            }
            if (_tested is { } tested)
            {
                _tested = null;
                // je: the null path is the branch target; jne: the null path falls through to the next instruction.
                ulong? nullPath = mnemonic == Mnemonic.Je ? instruction.NearBranchTarget : mnemonic == Mnemonic.Jne ? instruction.NextIP : null;
                if (nullPath is { } at && at > instruction.IP)
                {
                    if (!_nullPaths.TryGetValue(at, out var list))
                        _nullPaths[at] = list = new List<Access>();
                    list.Add(tested);
                }
                else
                    accesses.Add(tested with { Check = "checked" });
            }
            if (_loaded.Count == 0)
                return;
            // test r, r or cmp r, 0 on a loaded register is a null test.
            if ((mnemonic == Mnemonic.Test && instruction.Op0Kind == OpKind.Register && instruction.Op1Kind == OpKind.Register
                    && instruction.Op0Register.GetFullRegister() == instruction.Op1Register.GetFullRegister())
                || (mnemonic == Mnemonic.Cmp && instruction.Op0Kind == OpKind.Register && instruction.Op1Kind is OpKind.Immediate8to64 or OpKind.Immediate32to64
                    && instruction.GetImmediate(1) == 0))
            {
                if (_loaded.Remove(instruction.Op0Register.GetFullRegister(), out var tested2))
                {
                    _tested = tested2.Read;
                    return;
                }
            }
            var info = _info.GetInfo(instruction);
            foreach (var memory in info.GetUsedMemory())
                if (memory.Base != Register.None && _loaded.Remove(memory.Base.GetFullRegister(), out var load))
                    accesses.Add(load.Read with { Check = "unchecked" });
            if (instruction.FlowControl is FlowControl.Call or FlowControl.IndirectCall or FlowControl.Return or FlowControl.UnconditionalBranch or FlowControl.IndirectBranch)
            {
                Flush(accesses, _ => true);
                return;
            }
            // Any other use of a loaded register (passed on, stored, copied or overwritten) ends its classification.
            var used = new HashSet<Register>();
            foreach (var register in info.GetUsedRegisters())
                used.Add(register.Register.GetFullRegister());
            Flush(accesses, register => used.Contains(register) || _count - _loaded[register].Loaded > CheckWindow);
        }

        private void Flush(List<Access> accesses, Func<Register, bool> which)
        {
            foreach (var register in new List<Register>(_loaded.Keys))
                if (which(register))
                {
                    accesses.Add(_loaded[register].Read with { Check = "unused" });
                    _loaded.Remove(register);
                }
        }
    }
}
