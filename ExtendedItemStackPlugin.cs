using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Jotunn.Configs;
using Jotunn.Managers;
using Jotunn.Utils;
using UnityEngine;

namespace ExtendedItemStack
{
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency("com.jotunn.jotunn", BepInDependency.DependencyFlags.HardDependency)]
    public sealed class ExtendedItemStackPlugin : BaseUnityPlugin
    {
        public const string Guid = "saltyH.ExtendedItemStack";
        public const string Name = "ExtendedItemStack";
        public const string Version = "1.0.0";
        public const int SerializationSafeStackLimit = 65535;

        internal static ExtendedItemStackPlugin Instance;
        internal static ManualLogSource Log;
        internal static ConfigEntry<double> StackMultiplier;
        internal static ConfigEntry<float> ItemWeightMultiplier;
        internal static ConfigEntry<float> PlayerWeightMultiplier;
        internal static ConfigEntry<int> MaxStackSize;

        private Harmony _harmony;
        private readonly Dictionary<string, ItemDefaults> _prefabDefaults = new Dictionary<string, ItemDefaults>(StringComparer.Ordinal);
        // Keep per-object originals for mod-added prefabs which are not yet in ObjectDB.
        private readonly Dictionary<ItemDrop.ItemData.SharedData, ItemDefaults> _unknownDefaults =
            new Dictionary<ItemDrop.ItemData.SharedData, ItemDefaults>();

        private struct ItemDefaults
        {
            public int Stack;
            public float Weight;
            public ItemDefaults(int stack, float weight) { Stack = stack; Weight = weight; }
        }

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            var synced = new ConfigurationManagerAttributes { IsAdminOnly = true };
            StackMultiplier = Config.Bind("Multiplier", "ItemMaxStackMultiplier", 2d,
                new ConfigDescription("Multiply original stack limits. Does not stack originally unstackable items.",
                    new AcceptableValueRange<double>(0.01d, 1000000d), synced));
            ItemWeightMultiplier = Config.Bind("Multiplier", "ItemWeightMultiplier", 1f,
                new ConfigDescription("Multiply original item weights (0 = weightless).",
                    new AcceptableValueRange<float>(0f, 1000f), new ConfigurationManagerAttributes { IsAdminOnly = true }));
            PlayerWeightMultiplier = Config.Bind("Multiplier", "PlayerWeightMultiplier", 1f,
                new ConfigDescription("Multiply the player's base carry capacity; status-effect bonuses remain independent.",
                    new AcceptableValueRange<float>(0.01f, 1000f), new ConfigurationManagerAttributes { IsAdminOnly = true }));
            MaxStackSize = Config.Bind("Safety", "MaxStackSize", SerializationSafeStackLimit,
                new ConfigDescription("Upper limit for an individual stack. Never exceeds 65535 for vanilla save compatibility.",
                    new AcceptableValueRange<int>(1, SerializationSafeStackLimit),
                    new ConfigurationManagerAttributes { IsAdminOnly = true }));

            StackMultiplier.SettingChanged += OnSettingsChanged;
            ItemWeightMultiplier.SettingChanged += OnSettingsChanged;
            PlayerWeightMultiplier.SettingChanged += OnSettingsChanged;
            MaxStackSize.SettingChanged += OnSettingsChanged;
            ItemManager.OnItemsRegistered += OnItemsRegistered;
            ItemManager.OnItemsRegisteredFejd += OnItemsRegistered;
            SynchronizationManager.OnConfigurationSynchronized += OnConfigSynchronized;
            _harmony = new Harmony(Guid);
            _harmony.PatchAll(typeof(ExtendedItemStackPlugin).Assembly);
            Logger.LogInfo($"{Name} {Version} by saltyH loaded. Per-stack safety limit: {SerializationSafeStackLimit}.");
        }

        private void OnDestroy()
        {
            ItemManager.OnItemsRegistered -= OnItemsRegistered;
            ItemManager.OnItemsRegisteredFejd -= OnItemsRegistered;
            SynchronizationManager.OnConfigurationSynchronized -= OnConfigSynchronized;
            StackMultiplier.SettingChanged -= OnSettingsChanged;
            ItemWeightMultiplier.SettingChanged -= OnSettingsChanged;
            PlayerWeightMultiplier.SettingChanged -= OnSettingsChanged;
            MaxStackSize.SettingChanged -= OnSettingsChanged;
            _harmony?.UnpatchSelf();
            if (ReferenceEquals(Instance, this)) Instance = null;
        }

        private void OnItemsRegistered() => ApplyDatabase();

        private void OnConfigSynchronized(object sender, ConfigurationSynchronizationEventArgs args)
        {
            // Only refresh when this plugin was included in a synchronization (or the initial sync).
            RefreshAll();
        }

        private void OnSettingsChanged(object sender, EventArgs args) => RefreshAll();

        private static int ComputeStack(int original)
        {
            if (original <= 1) return original;
            double product = original * StackMultiplier.Value;
            if (double.IsNaN(product)) return original;
            int ceiling = Math.Max(1, Math.Min(SerializationSafeStackLimit, MaxStackSize.Value));
            return (int)Math.Max(1d, Math.Min(ceiling, Math.Floor(product)));
        }

        private static float ComputeWeight(float original)
        {
            double value = original * (double)ItemWeightMultiplier.Value;
            if (double.IsNaN(value) || value < 0d) return original;
            return (float)Math.Min(float.MaxValue, value);
        }

        private static void ApplyShared(ItemDrop.ItemData.SharedData shared, ItemDefaults original)
        {
            if (shared == null) return;
            shared.m_maxStackSize = ComputeStack(original.Stack);
            shared.m_weight = ComputeWeight(original.Weight);
        }

        internal void ApplyDatabase()
        {
            var db = ObjectDB.instance;
            if (db == null || db.m_items == null) return;
            foreach (GameObject prefab in db.m_items)
            {
                if (prefab == null) continue;
                var drop = prefab.GetComponent<ItemDrop>();
                if (drop?.m_itemData?.m_shared == null) continue;
                // Preserve the first seen vanilla/unmodified prefab values, including custom items.
                if (!_prefabDefaults.TryGetValue(prefab.name, out var defaults))
                {
                    defaults = new ItemDefaults(drop.m_itemData.m_shared.m_maxStackSize,
                                                drop.m_itemData.m_shared.m_weight);
                    _prefabDefaults.Add(prefab.name, defaults);
                }
                ApplyShared(drop.m_itemData.m_shared, defaults);
            }
        }

        internal void ApplyItem(ItemDrop drop)
        {
            if (drop?.m_itemData?.m_shared == null) return;
            string name = drop.m_itemData.m_dropPrefab != null
                ? drop.m_itemData.m_dropPrefab.name : drop.gameObject.name;
            // Awake can occur before ObjectDB has populated or before dropPrefab is assigned.
            if (_prefabDefaults.TryGetValue(name, out var original))
            {
                ApplyShared(drop.m_itemData.m_shared, original);
            }
            else if (_unknownDefaults.TryGetValue(drop.m_itemData.m_shared, out original))
            {
                ApplyShared(drop.m_itemData.m_shared, original);
            }
            else
            {
                original = new ItemDefaults(drop.m_itemData.m_shared.m_maxStackSize,
                                            drop.m_itemData.m_shared.m_weight);
                _unknownDefaults.Add(drop.m_itemData.m_shared, original);
                ApplyShared(drop.m_itemData.m_shared, original);
            }
        }

        private void RefreshAll()
        {
            ApplyDatabase();
            // A config-change scan is deliberately one-shot, never per frame.
            // Update current item instances as well as prefab data.
            foreach (var drop in Resources.FindObjectsOfTypeAll<ItemDrop>())
                if (drop != null) ApplyItem(drop);
            RefreshInventory(Player.m_localPlayer != null ? Player.m_localPlayer.GetInventory() : null);
            foreach (var container in Resources.FindObjectsOfTypeAll<Container>())
                if (container != null) RefreshInventory(container.GetInventory());
        }

        private void RefreshInventory(Inventory inventory)
        {
            if (inventory == null) return;
            foreach (var item in inventory.GetAllItems())
            {
                if (item?.m_shared == null) continue;
                string name = item.m_dropPrefab != null ? item.m_dropPrefab.name : null;
                if (name != null && _prefabDefaults.TryGetValue(name, out var defaults))
                    ApplyShared(item.m_shared, defaults);
            }
            // Update cached current weight without raising Changed() or triggering a save.
            AccessTools.Method(typeof(Inventory), "UpdateTotalWeight")?.Invoke(inventory, null);
        }

        [HarmonyPatch(typeof(ObjectDB), "Awake")]
        private static class ObjectDBAwakePatch
        {
            [HarmonyPostfix, HarmonyPriority(Priority.Last)]
            private static void Postfix() => Instance?.ApplyDatabase();
        }

        [HarmonyPatch(typeof(ObjectDB), "CopyOtherDB")]
        private static class ObjectDBCopyPatch
        {
            [HarmonyPostfix, HarmonyPriority(Priority.Last)]
            private static void Postfix() => Instance?.ApplyDatabase();
        }

        [HarmonyPatch(typeof(ItemDrop), "Awake")]
        private static class ItemAwakePatch
        {
            [HarmonyPostfix, HarmonyPriority(Priority.Last)]
            private static void Postfix(ItemDrop __instance) => Instance?.ApplyItem(__instance);
        }

        [HarmonyPatch(typeof(Player), "GetMaxCarryWeight")]
        private static class PlayerCarryWeightPatch
        {
            // Temporarily alter only the base before status effects are evaluated.
            // Finalizer restores it even if another patch or the game throws.
            [HarmonyPrefix]
            private static void Prefix(Player __instance, out float __state)
            {
                __state = __instance.m_maxCarryWeight;
                if (PlayerWeightMultiplier != null)
                    __instance.m_maxCarryWeight = (float)Math.Min(float.MaxValue,
                        __state * (double)PlayerWeightMultiplier.Value);
            }

            [HarmonyFinalizer]
            private static void Finalizer(Player __instance, float __state)
            {
                __instance.m_maxCarryWeight = __state;
            }
        }
    }
}
