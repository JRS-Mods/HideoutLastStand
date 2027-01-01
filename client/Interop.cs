using Comfort.Common;
using EFT;
using Il2CppInterop.Runtime.InteropTypes;

namespace HideoutSiege
{
    internal static class Interop
    {
        /// <summary>The same object. One of the game's by what it wraps: each look at one can give a new wrapper.</summary>
        internal static bool Same(object a, object b) =>
            a is Il2CppObjectBase x && b is Il2CppObjectBase y ? x.Pointer == y.Pointer : ReferenceEquals(a, b);

        // The hideout's own world (still loaded behind the menu), not a raid's. Since 1.3.5 it's no HideoutGameWorld: it's
        // known by its location.
        internal static bool IsHideout(GameWorld world) => world != null && world.LocationId == "hideout";
        internal static GameWorld HideoutWorld => Singleton<GameWorld>.Instantiated && IsHideout(Singleton<GameWorld>.Instance) ? Singleton<GameWorld>.Instance : null;

        // The game's SetEmptyHands, but dispatched here rather than by the game: a Fika bot's il2cpp slot for it holds Fika's
        // Proceed(Weapon), which throws, so the bot never puts his gun away.
        internal static void EmptyHands(Player player, System.Action<Result<IEmptyHandsController>> done)
        {
            player.Proceed(true, result =>
            {
                player.SetInHands(false);
                done?.Invoke(result);
            });
        }
    }
}
