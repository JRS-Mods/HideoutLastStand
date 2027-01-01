using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Diagnostics.Runtime;

// hang <pid> [out.txt]: each thread of a hung process, its native stack (dbghelp, with Microsoft's and Unity's symbol
// servers, unless HANG_NOSYM is set) and for a .NET thread its managed stack and GC mode (ClrMD).
internal static unsafe class Program
{
    private const string Debuggers = @"C:\Program Files (x86)\Windows Kits\10\Debuggers\x64\";
    private const int SymbolInfoSize = 88, NameChars = 1000;

    private static int Main(string[] args)
    {
        if (args.Length < 1 || !int.TryParse(args[0], out int pid)) { Console.Error.WriteLine("hang <pid> [out.txt]"); return 1; }
        NativeLibrary.SetDllImportResolver(typeof(Program).Assembly, (name, _, _) =>
            name == "dbghelp" && File.Exists(Debuggers + "dbghelp.dll") ? NativeLibrary.Load(Debuggers + "dbghelp.dll") : IntPtr.Zero);
        var o = new StringBuilder();
        o.AppendLine($"Process {pid} at {DateTime.Now:HH:mm:ss}");
        using var dt = Attach(pid, o);
        using var rt = dt?.ClrVersions.FirstOrDefault()?.CreateRuntime();
        var managed = Managed(rt, o);
        Native(pid, managed, rt, o);
        if (args.Length > 1) File.WriteAllText(args[1], o.ToString());
        else Console.Write(o);
        return 0;
    }

    private static DataTarget Attach(int pid, StringBuilder o)
    {
        try { return DataTarget.CreateSnapshotAndAttach(pid); }
        catch (Exception e) { o.AppendLine("ClrMD: " + e.Message); return null; }
    }

    private static Dictionary<uint, List<string>> Managed(ClrRuntime rt, StringBuilder o)
    {
        var byThread = new Dictionary<uint, List<string>>();
        if (rt == null) { o.AppendLine("No .NET runtime in it."); return byThread; }
        try
        {
            o.AppendLine($".NET {rt.ClrInfo.Version}, {rt.Threads.Length} threads, heap {(rt.Heap.CanWalkHeap ? "walkable" : "NOT walkable: a GC is under way")}");
            foreach (var t in rt.Threads)
            {
                var lines = new List<string>
                {
                    $"  .NET thread {t.ManagedThreadId}: {t.GCMode}{(t.IsFinalizer ? ", finalizer" : "")}, {t.State}{(t.LockCount > 0 ? $", {t.LockCount} locks" : "")}"
                };
                foreach (var f in t.EnumerateStackTrace().Take(80))
                    lines.Add($"    {f.StackPointer:x12} {f.InstructionPointer:x12} {(f.Method != null ? f.Method.Signature : $"[{f.FrameName ?? f.Kind.ToString()}] {Code(rt, f.InstructionPointer)}")}");
                byThread[t.OSThreadId] = lines;
            }
        }
        catch (Exception e) { o.AppendLine("ClrMD: " + e.Message); }
        return byThread;
    }

    // What .NET has at a code address: a method, a stub or a helper.
    private static string Code(ClrRuntime rt, ulong ip)
    {
        if (rt == null || ip == 0) return "";
        try
        {
            var m = rt.GetMethodByInstructionPointer(ip);
            if (m != null) return m.Signature ?? m.Name;
            return rt.GetJitHelperFunctionName(ip) ?? "";
        }
        catch (Exception) { return ""; }
    }

    private static void Native(int pid, Dictionary<uint, List<string>> managed, ClrRuntime rt, StringBuilder o)
    {
        using var proc = Process.GetProcessById(pid);
        var modules = proc.Modules.Cast<ProcessModule>()
            .Select(m => (Base: (ulong)m.BaseAddress, Size: (ulong)m.ModuleMemorySize, Name: m.ModuleName)).OrderBy(m => m.Base).ToArray();
        IntPtr hp = OpenProcess(0x410, false, pid);
        SymSetOptions(0x2 | 0x4 | 0x200 | 0x10000 | 0x80000);
        string cache = Path.Combine(Path.GetTempPath(), "SymbolCache");
        string path = Environment.GetEnvironmentVariable("HANG_NOSYM") != null ? null
            : $"srv*{cache}*https://msdl.microsoft.com/download/symbols;srv*{cache}*http://symbolserver.unity3d.com/";
        if (!SymInitializeW(hp, path, true)) o.AppendLine("SymInitialize failed: " + Marshal.GetLastWin32Error());
        IntPtr dbghelp = NativeLibrary.Load(Debuggers + "dbghelp.dll");
        IntPtr tables = NativeLibrary.GetExport(dbghelp, "SymFunctionTableAccess64"), bases = NativeLibrary.GetExport(dbghelp, "SymGetModuleBase64");
        byte* ctx = (byte*)NativeMemory.AlignedAlloc(1232, 16);
        byte* frame = (byte*)NativeMemory.Alloc(512);
        byte* sym = (byte*)NativeMemory.Alloc(SymbolInfoSize + NameChars * 2 + 16);
        foreach (ProcessThread pt in proc.Threads)
        {
            int tid = pt.Id;
            string state;
            try { state = pt.ThreadState == System.Diagnostics.ThreadState.Wait ? $"waiting ({pt.WaitReason})" : pt.ThreadState.ToString(); }
            catch (Exception) { state = "?"; }
            o.AppendLine().AppendLine($"Thread {tid} (0x{tid:x}), {state}");
            IntPtr ht = OpenThread(0x4A, false, tid);
            if (ht == IntPtr.Zero) { o.AppendLine("  can't open it"); continue; }
            bool suspended = SuspendThread(ht) != uint.MaxValue;
            try
            {
                NativeMemory.Clear(ctx, 1232);
                *(uint*)(ctx + 0x30) = 0x10000B;
                if (!GetThreadContext(ht, ctx)) { o.AppendLine("  no context"); continue; }
                NativeMemory.Clear(frame, 512);
                *(ulong*)frame = *(ulong*)(ctx + 0xF8); *(uint*)(frame + 12) = 3;
                *(ulong*)(frame + 32) = *(ulong*)(ctx + 0xA0); *(uint*)(frame + 44) = 3;
                *(ulong*)(frame + 48) = *(ulong*)(ctx + 0x98); *(uint*)(frame + 60) = 3;
                for (int i = 0; i < 64; i++)
                {
                    if (!StackWalk64(0x8664, hp, ht, frame, ctx, IntPtr.Zero, tables, bases, IntPtr.Zero)) break;
                    ulong pc = *(ulong*)frame;
                    if (pc == 0) break;
                    o.AppendLine($"  {i,2} {Name(hp, pc, modules, sym, rt)}");
                }
            }
            finally
            {
                if (suspended) ResumeThread(ht);
                CloseHandle(ht);
            }
            if (managed.TryGetValue((uint)tid, out var lines)) foreach (var l in lines) o.AppendLine(l);
        }
        SymCleanup(hp);
        CloseHandle(hp);
    }

    private static string Name(IntPtr hp, ulong pc, (ulong Base, ulong Size, string Name)[] modules, byte* sym, ClrRuntime rt)
    {
        var module = modules.FirstOrDefault(m => pc >= m.Base && pc < m.Base + m.Size);
        NativeMemory.Clear(sym, SymbolInfoSize + NameChars * 2);
        *(uint*)sym = SymbolInfoSize;
        *(uint*)(sym + 80) = NameChars;
        string name = "";
        if (SymFromAddrW(hp, pc, out ulong disp, sym))
        {
            string n = new string((char*)(sym + 84), 0, (int)Math.Min(*(uint*)(sym + 76), NameChars));
            name = disp < 0x10000 ? $"{n}+0x{disp:x}" : $"(somewhere after {n})";
        }
        if (module.Name != null) return $"{module.Name}+0x{pc - module.Base:x} {name}";
        string code = Code(rt, pc);
        return $"{pc:x12} {(code != "" ? code : name != "" ? name : "(in no module)")}";
    }

    [DllImport("kernel32", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32", SetLastError = true)] private static extern IntPtr OpenThread(uint access, bool inherit, int tid);
    [DllImport("kernel32")] private static extern uint SuspendThread(IntPtr thread);
    [DllImport("kernel32")] private static extern uint ResumeThread(IntPtr thread);
    [DllImport("kernel32", SetLastError = true)] private static extern bool GetThreadContext(IntPtr thread, void* context);
    [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("dbghelp")] private static extern uint SymSetOptions(uint options);
    [DllImport("dbghelp", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool SymInitializeW(IntPtr process, string path, bool invade);
    [DllImport("dbghelp")] private static extern bool SymCleanup(IntPtr process);
    [DllImport("dbghelp", SetLastError = true)] private static extern bool SymFromAddrW(IntPtr process, ulong address, out ulong displacement, void* symbol);
    [DllImport("dbghelp", SetLastError = true)]
    private static extern bool StackWalk64(uint machine, IntPtr process, IntPtr thread, void* frame, void* context, IntPtr readMemory,
        IntPtr functionTableAccess, IntPtr getModuleBase, IntPtr translateAddress);
}
