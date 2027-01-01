# ClassInjector puts an override in a vtable slot whose parameters it has seen don't match

**Versions:** SPTushonka 5.0.0, Il2CppInterop.Runtime 1.6.26+7a278fe, Fika 3.0.0.

**What happens:** when an injected class declares one method with a base virtual's name and parameter count, `FindOverrideByName` binds it to that slot. This happens even when `ParametersMatch` has just found that its parameters differ. `FindBaseInterfaceImplementation` makes a similar mistake with interface overloads that share a name and parameter count. Either way, the engine's calls through that slot land in the wrong method, with arguments of the wrong types.

## The four slots

We checked every injected class against its parent, comparing each vtable slot's method. That came to 318 classes and 992 overrides. Four slots hold a method with other parameters than the parent's:

| Class | Slot | Holds | The parent's |
|---|---|---|---|
| `Fika.Core.Main.Players.FikaBot` | 124 | `Proceed(Weapon, Callback<IFirearmHandsController>, bool)` | `Proceed(bool, Callback<IEmptyHandsController>, bool)` |
| `Fika.Core.Main.ObservedClasses.ObservedHealthController` | 68 | `ApplyItem(Item, OneAndList<EBodyPart>, float?)` | `ApplyItem(Item, EBodyPart, float?)` |
| `Fika.Core.Main.ObservedClasses.HandsControllers.ObservedFirearmController` | 189 | `SetAim(int)` | `SetAim(bool)` |
| `DynamicMaps.UI.Components.CircleMaskImage` | 43 | `OnPopulateMesh(VertexHelper)` | `OnPopulateMesh(Mesh)` |

The other slots we flagged at first were all an abstract parent's `EntryPointNotFoundMethodStub`, so they're fine.

You can see the first one in game: anything that empties a Fika bot's hands with `Proceed(true, …)` ends up in Fika's firearm `Proceed`, with `true` as the weapon, and throws.

## Why

`ClassInjector.FindOverrideByName`:

```csharp
MethodInfo[] array2 = array.Where(it => ParametersMatch(it, baseClasses)).ToArray();
if (array2.Length == 1) { ... return array2[0]; }
if (array2.Length > 1 || array.Length != 1 || boundMethods.Contains(array[0])) return null;
Logger.Instance.LogDebug("Bound {Method} of {Type} to the il2cpp slot by name, its parameters could not be confirmed", array[0], type);
return array[0];
```

The last two lines only run when `array2` is empty, which means `ParametersMatch` returned false for the one candidate. `ParametersMatch` only returns false when both class pointers are known and differ: it treats one it can't find as a match. So by the time those lines run, the parameters have been shown to differ, not just left unconfirmed.

We checked this in game by calling `ParametersMatch` ourselves with the parent method's classes. For `FikaBot.Proceed`, `ObservedFirearmController.SetAim` and `CircleMaskImage.OnPopulateMesh`, the class declares one method of that name and parameter count. `ParametersMatch` passes none of them, and every parent class was known. So all three came through those last two lines.

`ObservedHealthController.ApplyItem` goes wrong earlier, in `FindBaseInterfaceImplementation`, which runs before the other two lookups. Slot 68 implements `IHealthController`, and that interface declares two `ApplyItem` methods with three parameters, `ApplyItem(Item, OneAndList<EBodyPart>, float?)` first. The lookup gets the slot's method name from the native interface method, then takes the first method in the interface map with that name and parameter count:

```csharp
if (!(methodInfo.Name != text) && methodInfo.GetParameters().Length == parameterCount)
{
    MethodInfo methodInfo2 = interfaceMap.TargetMethods[j];
    return (methodInfo2?.DeclaringType == type) ? methodInfo2 : null;
}
```

So the slot of every `ApplyItem` overload with three parameters gets the first one's implementation. Slot 67 is that overload anyway, so only 68 is wrong. Had the lookup returned null, `type.GetMethod` with the native parameter types would have found the right method.

## Suggested fix

- In `FindOverrideByName`, return null there instead of `array[0]`. A candidate whose parameters couldn't be checked already passes `ParametersMatch`, so it's still bound in the `array2.Length == 1` branch. That fixes `Proceed`, `SetAim` and `OnPopulateMesh`.
- In `FindBaseInterfaceImplementation`, match the interface method by its parameters too, for example with `ParametersMatch` against the native interface method. Return null unless exactly one matches. That fixes `ApplyItem`.

## Checking for it

On a native class pointer, compare each `VTable[i].method` of an injected class with its parent's, and skip a parent's slot that holds `EntryPointNotFoundMethodStub`. Done that way, the check covers every injected class in a few milliseconds at the main menu. Ours is `dev/v5/VTableCheck.cs` in Tushonka: Hideout Last Stand.
