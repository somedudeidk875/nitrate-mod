using System;
using System.Collections.Concurrent;
using JetBrains.Annotations;
using Terraria;
using Terraria.ModLoader;

namespace Nitrate.API.Listeners;

/// <summary>
///     A static, toggleable watchdog that hooks into various unsafe methods to
///     suspend their execution until the watchdog is disabled.
/// </summary>
public static class ThreadUnsafeCallWatchdog
{
    [UsedImplicitly(ImplicitUseKindFlags.InstantiatedWithFixedConstructorSignature)]
    private sealed class ThreadUnsafeCallWatchdogImpl : ModSystem
    {
        public override void Load()
        {
            base.Load();

            On_Lighting.AddLight_int_int_int_float += On_LightingOnAddLight_int_int_int_float;
            On_Lighting.AddLight_int_int_float_float_float += AddLight_int_int_float_float_float;
        }

        private static void On_LightingOnAddLight_int_int_int_float(On_Lighting.orig_AddLight_int_int_int_float orig, int i, int j, int torchId, float lightAmount)
        {
            if (enabled)
            {
                torchOrig = orig;
                pending.Enqueue(new PendingLight(i, j, torchId, lightAmount, 0f, 0f, true));

                return;
            }

            orig(i, j, torchId, lightAmount);
        }

        private static void AddLight_int_int_float_float_float(On_Lighting.orig_AddLight_int_int_float_float_float orig, int i, int j, float r, float g, float b)
        {
            if (enabled)
            {
                colorOrig = orig;
                pending.Enqueue(new PendingLight(i, j, 0, r, g, b, false));

                return;
            }

            orig(i, j, r, g, b);
        }
    }

    //a struct queued by value
    private readonly struct PendingLight(int i, int j, int torchId, float a, float b, float c, bool torch)
    {
        public void Invoke()
        {
            if (torch)
            {
                torchOrig?.Invoke(i, j, torchId, a);
            }
            else
            {
                colorOrig?.Invoke(i, j, a, b, c);
            }
        }
    }

    private static readonly ConcurrentQueue<PendingLight> pending = new();

    //the orig delegates are stable for the lifetime of the hook so they are held once instead of being captured per call
    private static On_Lighting.orig_AddLight_int_int_int_float? torchOrig;
    private static On_Lighting.orig_AddLight_int_int_float_float_float? colorOrig;

    private static volatile bool enabled;

    /// <summary>
    ///     Whether the watchdog is currently enabled.
    /// </summary>
    public static bool Enabled => enabled;

    /// <summary>
    ///     Enables the watchdog.
    /// </summary>
    public static void Enable()
    {
        enabled = true;
        pending.Clear();
    }

    /// <summary>
    ///     Disables the watchdog and executes all pending calls.
    /// </summary>
    public static void Disable()
    {
        enabled = false;

        while (pending.TryDequeue(out var light))
        {
            light.Invoke();
        }
    }
}
