using System;
using System.Linq;
using System.Reflection;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Runtime;

namespace HideoutSiege.Dev
{
    // Injected classes with a vtable slot that holds something other than an override of the parent's method there: the
    // game calling that method runs the wrong one (FikaBot's Proceed(Weapon) sits in Player's Proceed(bool) slot).
    internal static unsafe class VTableCheck
    {
        internal static void Run()
        {
            int classes = 0, overrides = 0, bad = 0;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string where;
                try { where = asm.Location; } catch (Exception) { continue; }
                if (string.IsNullOrEmpty(where) || where.IndexOf("\\plugins\\", StringComparison.OrdinalIgnoreCase) < 0) continue;
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
                foreach (var t in types)
                {
                    if (t.IsGenericTypeDefinition) continue;
                    IntPtr klass;
                    try { klass = Il2CppClassPointerStore.GetNativeClassPointer(t); } catch (Exception) { continue; }
                    if (klass == IntPtr.Zero) continue;
                    IntPtr parent = IL2CPP.il2cpp_class_get_parent(klass);
                    if (parent == IntPtr.Zero) continue;
                    classes++;
                    var child = UnityVersionHandler.Wrap((Il2CppClass*)klass);
                    var mother = UnityVersionHandler.Wrap((Il2CppClass*)parent);
                    int n = Math.Min(child.VTableCount, mother.VTableCount);
                    for (int i = 0; i < n; i++)
                    {
                        IntPtr mine = (IntPtr)child.VTable[i].method, theirs = (IntPtr)mother.VTable[i].method;
                        if (mine == theirs || mine == IntPtr.Zero || theirs == IntPtr.Zero) continue;
                        overrides++;
                        string a = Signature(mine), b = Signature(theirs);
                        // An abstract method's slot holds a stub in the parent.
                        if (a == b || b.StartsWith("EntryPointNotFoundMethodStub(")) continue;
                        bad++;
                        Driver.Log.LogWarning($"[test] vtable: {t.FullName} slot {i} holds {a}, its parent's is {b} ({Why(t, theirs)})");
                        string bare = b.Substring(0, b.IndexOf('('));
                        for (int j = 0; j < n; j++)
                        {
                            if (j == i || mother.VTable[j].method == null) continue;
                            string other = Signature((IntPtr)mother.VTable[j].method);
                            if (other.StartsWith(bare + "(")) Driver.Log.LogWarning($"[test] vtable:   its slot {j} is {other} in the parent, {Signature((IntPtr)child.VTable[j].method)} here");
                        }
                    }
                }
            }
            Driver.Log.LogInfo($"[test] vtable: {classes} injected classes, {overrides} overrides, {bad} in the wrong slot.");
        }

        // What ClassInjector.FindOverrideByName had to go on: the type's methods of that name and count, and how many of them
        // its ParametersMatch passes against the parent's parameters.
        private static MethodInfo parametersMatch;
        private static string Why(Type t, IntPtr theirs)
        {
            try
            {
                parametersMatch ??= typeof(IL2CPP).Assembly.GetType("Il2CppInterop.Runtime.Injection.ClassInjector")
                    ?.GetMethod("ParametersMatch", BindingFlags.NonPublic | BindingFlags.Static);
                if (parametersMatch == null) return "no ParametersMatch";
                string name = IL2CPP.il2cpp_method_get_name_(theirs);
                uint count = IL2CPP.il2cpp_method_get_param_count(theirs);
                var classes = new IntPtr[count];
                for (uint p = 0; p < count; p++) classes[p] = IL2CPP.il2cpp_class_from_il2cpp_type(IL2CPP.il2cpp_method_get_param(theirs, p));
                var named = t.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .Where(m => m.Name == name && m.GetParameters().Length == count).ToArray();
                var passed = named.Where(m => (bool)parametersMatch.Invoke(null, new object[] { m, classes })).ToArray();
                string which = passed.Length == 0 ? "" : ": " + string.Join(", ", passed.Select(m => $"{m.Name}({string.Join(", ", m.GetParameters().Select(x => x.ParameterType.Name))})"));
                return $"{named.Length} declared {name} with {count} parameters, ParametersMatch passes {passed.Length}{which}, unknown parent classes {classes.Count(c => c == IntPtr.Zero)}";
            }
            catch (Exception e) { return "couldn't tell: " + e.Message; }
        }

        private static string Signature(IntPtr method)
        {
            string name = IL2CPP.il2cpp_method_get_name_(method) ?? "?";
            int dot = name.LastIndexOf('.');
            if (dot >= 0) name = name.Substring(dot + 1);
            uint count = IL2CPP.il2cpp_method_get_param_count(method);
            var args = new string[count];
            for (uint p = 0; p < count; p++) args[p] = IL2CPP.il2cpp_type_get_name_(IL2CPP.il2cpp_method_get_param(method, p));
            return $"{name}({string.Join(", ", args)})";
        }
    }
}
