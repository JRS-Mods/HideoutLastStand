#:property PublishAot=false
#:property TargetFramework=net10.0
// Reads Il2CppInterop's MethodAddressToToken.db and MethodXrefScanCache.db (BepInEx/interop) without the game: who calls a
// method, what it calls, and the method at a GameAssembly address. No dummy assemblies needed.
// usage: dotnet run --file dev/v5/xref/xref.cs -- <interop dir> users|uses <Assembly.dll> <Type.Full.Name> <Method>
//        dotnet run --file dev/v5/xref/xref.cs -- <interop dir> map <out.tsv>
//        dotnet run --file dev/v5/xref/xref.cs -- <interop dir> at <hex rva>...
using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;

var dir = args[0];
var map = new TokenMap(Path.Combine(dir, "MethodAddressToToken.db"), dir);
var cache = File.ReadAllBytes(Path.Combine(dir, "MethodXrefScanCache.db"));

switch (args[1])
{
    case "map":
        using (var w = new StreamWriter(args[2]))
            for (int i = 0; i < map.Count; i++) w.WriteLine($"{map.Rvas[i]:X}\t{map.Name(i)}");
        Console.WriteLine($"{map.Count} methods");
        break;
    case "at":
        foreach (var a in args.Skip(2))
        {
            long rva = Convert.ToInt64(a, 16);
            int i = map.Floor(rva);
            Console.WriteLine($"{rva:X} = {(i < 0 ? "?" : $"{map.Name(i)} +0x{rva - map.Rvas[i]:X} (starts {map.Rvas[i]:X})")}");
        }
        break;
    case "users":
    case "uses":
        var md = map.Reader(args[2]);
        foreach (var (name, attr) in Methods(md, args[3], args[4]))
        {
            var (from, to) = args[1] == "users" ? (attr.RefStart, attr.RefEnd) : (attr.XrefStart, attr.XrefEnd);
            Console.WriteLine($"== {name}: {args[1]} {to - from}");
            for (int i = from; i < to; i++)
            {
                int o = 16 + i * 24;
                long address = BitConverter.ToInt64(cache, o), foundAt = BitConverter.ToInt64(cache, o + 8);
                int type = BitConverter.ToInt32(cache, o + 16);
                int k = map.Exact(address);
                string what = type == 0 ? $"global {address:X}" : k >= 0 ? map.Name(k) : $"? {address:X}";
                Console.WriteLine($"  {what}   (rva {address:X}, at {foundAt:X})");
            }
        }
        break;
}

static IEnumerable<(string, Attr)> Methods(MetadataReader md, string typeName, string method)
{
    foreach (var th in md.TypeDefinitions)
    {
        if (TokenMap.TypeName(md, th) != typeName) continue;
        var t = md.GetTypeDefinition(th);
        foreach (var mh in t.GetMethods())
        {
            var m = md.GetMethodDefinition(mh);
            if (md.GetString(m.Name) != method) continue;
            Attr? found = null;
            foreach (var ch in m.GetCustomAttributes())
            {
                var ca = md.GetCustomAttribute(ch);
                if (ca.Constructor.Kind != HandleKind.MemberReference) continue;
                var parent = md.GetMemberReference((MemberReferenceHandle)ca.Constructor).Parent;
                if (parent.Kind != HandleKind.TypeReference || md.GetString(md.GetTypeReference((TypeReferenceHandle)parent).Name) != "CachedScanResultsAttribute") continue;
                var v = ca.DecodeValue(new Prims());
                var a = new Attr();
                foreach (var n in v.NamedArguments)
                {
                    long x = Convert.ToInt64(n.Value);
                    switch (n.Name) { case "RefRangeStart": a.RefStart = (int)x; break; case "RefRangeEnd": a.RefEnd = (int)x; break; case "XrefRangeStart": a.XrefStart = (int)x; break; case "XrefRangeEnd": a.XrefEnd = (int)x; break; }
                }
                found = a;
            }
            if (found != null) yield return ($"{typeName}::{method}{TokenMap.Sig(md, m)}", found);
        }
    }
}

class Attr { public int RefStart, RefEnd, XrefStart, XrefEnd; }

class Prims : ICustomAttributeTypeProvider<object>
{
    public object GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode;
    public object GetSystemType() => "Type";
    public object GetSZArrayType(object elementType) => elementType;
    public object GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => handle;
    public object GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => handle;
    public object GetTypeFromSerializedName(string name) => name;
    public PrimitiveTypeCode GetUnderlyingEnumType(object type) => PrimitiveTypeCode.Int32;
    public bool IsSystemType(object type) => false;
}

class TokenMap
{
    public readonly long[] Rvas;
    readonly int[] tokens, asm;
    readonly string[] names;
    readonly string dir;
    readonly Dictionary<int, MetadataReader?> readers = new();
    readonly Dictionary<string, MetadataReader> byName = new();
    public int Count => Rvas.Length;

    public TokenMap(string path, string dir)
    {
        this.dir = dir;
        var b = File.ReadAllBytes(path);
        int nAsm = BitConverter.ToInt32(b, 8), n = BitConverter.ToInt32(b, 12), data = BitConverter.ToInt32(b, 16);
        using var br = new BinaryReader(new MemoryStream(b, 20, b.Length - 20), Encoding.UTF8);
        names = new string[nAsm];
        for (int i = 0; i < nAsm; i++) names[i] = br.ReadString();
        Rvas = new long[n]; tokens = new int[n]; asm = new int[n];
        for (int i = 0; i < n; i++)
        {
            Rvas[i] = BitConverter.ToInt64(b, data + i * 8);
            tokens[i] = BitConverter.ToInt32(b, data + n * 8 + i * 8);
            asm[i] = BitConverter.ToInt32(b, data + n * 8 + i * 8 + 4);
        }
    }

    public int Exact(long rva) { int i = Array.BinarySearch(Rvas, rva); return i >= 0 ? i : -1; }
    public int Floor(long rva) { int i = Array.BinarySearch(Rvas, rva); return i >= 0 ? i : ~i - 1; }

    public MetadataReader Reader(string file)
    {
        if (byName.TryGetValue(file, out var r)) return r;
        var pe = new PEReader(File.OpenRead(Path.Combine(dir, file)));
        return byName[file] = pe.GetMetadataReader();
    }

    public string Name(int i)
    {
        if (!readers.TryGetValue(asm[i], out var md))
        {
            var file = names[asm[i]].Split(',')[0] + ".dll";
            md = File.Exists(Path.Combine(dir, file)) ? Reader(file) : null;
            readers[asm[i]] = md;
        }
        if (md == null) return $"{names[asm[i]]}:{tokens[i]:X}";
        var mh = (MethodDefinitionHandle)MetadataTokens.Handle(tokens[i]);
        var m = md.GetMethodDefinition(mh);
        return $"{TypeName(md, m.GetDeclaringType())}::{md.GetString(m.Name)}{Sig(md, m)}";
    }

    public static string TypeName(MetadataReader md, TypeDefinitionHandle h)
    {
        var t = md.GetTypeDefinition(h);
        var name = md.GetString(t.Name);
        var outer = t.GetDeclaringType();
        if (!outer.IsNil) return TypeName(md, outer) + "+" + name;
        var ns = md.GetString(t.Namespace);
        return ns.Length > 0 ? ns + "." + name : name;
    }

    public static string Sig(MetadataReader md, MethodDefinition m)
    {
        try
        {
            var s = m.DecodeSignature(new Names(md), null);
            return "(" + string.Join(", ", s.ParameterTypes) + ")";
        }
        catch { return "(?)"; }
    }
}

class Names(MetadataReader md) : ISignatureTypeProvider<string, object?>
{
    public string GetArrayType(string e, ArrayShape s) => e + "[,]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr";
    public string GetGenericInstantiation(string g, ImmutableArray<string> a) => g + "<" + string.Join(",", a) + ">";
    public string GetGenericMethodParameter(object? c, int i) => "!!" + i;
    public string GetGenericTypeParameter(object? c, int i) => "!" + i;
    public string GetModifiedType(string m, string u, bool r) => u;
    public string GetPinnedType(string e) => e;
    public string GetPointerType(string e) => e + "*";
    public string GetPrimitiveType(PrimitiveTypeCode c) => c.ToString();
    public string GetSZArrayType(string e) => e + "[]";
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k) => md.GetString(md.GetTypeDefinition(h).Name);
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k) => md.GetString(md.GetTypeReference(h).Name);
    public string GetTypeFromSpecification(MetadataReader r, object? c, TypeSpecificationHandle h, byte k) => "spec";
}
