using PickupArtistReforged.Config;
using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;

namespace PickupArtistReforged.Code;
public static class PickupUtil
{
    private static TagSet? ToolTag;
    internal static void ClearToolTagCache() => ToolTag = default;
    public static ItemSlot GetBestSlotForPickup(ItemSlot activeSlot, IPlayer player, ItemStack? target)
    {
        if (target is null) return activeSlot;

        if(!PickupArtistReforgedConfig.KnownRemoteConfigs.TryGetValue(player.PlayerUID, out var config))
        {
            player.Entity.Api.Logger.Warning("[pickupartistreforged] client config of player '{0}' is not known by the server, using server defaults", player.PlayerName);
            config = PickupArtistReforgedConfig.LocalInstance!;
        }
        ToolTag ??= player.Entity.Api.CollectibleTagRegistry.CreateTagSet("tool");

        var hotbar = player.InventoryManager.GetHotbarInventory();
        var dummySlot = new DummySlot(target);
        ItemSlot? bestSlot;

        foreach(var pickupPriority in config.PickupPriorities)
        {
            switch (pickupPriority)
            {
                case PickupSlotPriority.HotbarSlotClosestToBeingFilled:
                    bestSlot = GetClosestToFullItemSlot(hotbar, dummySlot);
                    if (bestSlot is not null) return bestSlot;
                    break;

                case PickupSlotPriority.ActiveHotbarSlotIfEmpty:
                    if (activeSlot is { Empty: true } && activeSlot.CanHold(dummySlot)) return activeSlot;
                    break;

                case PickupSlotPriority.BackpackSlotClosestToBeingFilled:
                    bestSlot = GetClosestToFullItemSlot(GetStorageSlots(player, true), dummySlot);
                    if (bestSlot is not null) return bestSlot;
                    break;

                case PickupSlotPriority.BestSuitedSlot:
                    bestSlot = GetBestStorageSlot(player, dummySlot);
                    if (bestSlot is not null) return bestSlot;
                    break;

                case PickupSlotPriority.EmptyBackpackSlot:
                    bestSlot = GetFirstEmptySlot(GetStorageSlots(player, true), dummySlot);
                    if (bestSlot is not null) return bestSlot;
                    break;

                case PickupSlotPriority.EmptyHotbarSlot:
                    bestSlot = GetFirstEmptySlot(hotbar, dummySlot);
                    if (bestSlot is not null) return bestSlot;
                    break;

                case PickupSlotPriority.HotBarSlotIfTool:
                    if(target.Collectible.Tool is null && !target.Collectible.GetTags(target).Overlaps(ToolTag.Value)) break;

                    bestSlot = GetFirstEmptySlot(hotbar, dummySlot);
                    if (bestSlot is not null) return bestSlot;
                    break;
            }
        }

        return activeSlot;
    }

    public static ItemSlot GetBestSlotForDropoff(ItemSlot activeSlot, IPlayer player, ItemStack? target)
    {
        if (target is null) return activeSlot;

        if(!PickupArtistReforgedConfig.KnownRemoteConfigs.TryGetValue(player.PlayerUID, out var config))
        {
            player.Entity.Api.Logger.Warning("[pickupartistreforged] client config of player '{0}' is not known by the server, using server defaults", player.PlayerName);
            config = PickupArtistReforgedConfig.LocalInstance!;
        }
        
        var hotbar = player.InventoryManager.GetHotbarInventory();
        ItemSlot? bestSlot;

        foreach(var pickupPriority in config.DropoffPriorities)
        {
            switch (pickupPriority)
            {
                case DropoffSlotPriority.ActiveHotbarSlotIfMatching:
                    if (!activeSlot.Empty && target.Collectible.Equals(activeSlot.Itemstack, target, GlobalConstants.IgnoredStackAttributes))
                    {
                        return activeSlot;
                    }
                    break;

                case DropoffSlotPriority.BackpackslotClosestToEmpty:
                    bestSlot = GetSlotWithLeastItems(GetStorageSlots(player, false), target);
                    if (bestSlot is not null) return bestSlot;
                    break;

                case DropoffSlotPriority.HotbarslotClosestToEmpty:
                    bestSlot = GetSlotWithLeastItems(hotbar, target);
                    if (bestSlot is not null) return bestSlot;
                    break;
            }
        }

        return activeSlot;
    }

    public static bool TryGiveItemStack(IPlayer player, ItemStack stack, bool slotNotifyEffect, ItemSlot? targetSlot)
    {
        var dummySlot = new DummySlot(stack);
        ItemSlot? previousTargetSlot = null;
        do
        {
            if(targetSlot is null)
            {
                targetSlot = GetBestSlotForPickup(previousTargetSlot ?? player.InventoryManager.ActiveHotbarSlot, player, stack);
                if(targetSlot is null || targetSlot == previousTargetSlot)
                {
                    player.InventoryManager.TryGiveItemstack(stack, slotNotifyEffect);
                    break;
                }
            }
             // do we need the onitemgrabbed event?
            if(dummySlot.TryPutInto(player.Entity.World, targetSlot, stack.StackSize) > 0 && slotNotifyEffect)
            {
                targetSlot.MarkDirty();
                player.InventoryManager.NotifySlot(player, targetSlot);
                if(targetSlot == player.InventoryManager.ActiveHotbarSlot) player.InventoryManager.BroadcastHotbarSlot();
            }

            previousTargetSlot = targetSlot;
            targetSlot = null;
        }
        while(stack.StackSize > 0);

        return stack.StackSize <= 0;
    }

    // Keep hotbar priorities independent. InventoriesOrdered also includes open
    // containers and special-purpose inventories such as the creative catalogue.
    private static IEnumerable<InventoryBasePlayer> GetPlayerStorage(IPlayer player, bool forPickup)
    {
        foreach (var inventory in player.InventoryManager.InventoriesOrdered)
        {
            if (inventory is not InventoryBasePlayer storage) continue;
            if (storage.ClassName is GlobalConstants.hotBarInvClassName or GlobalConstants.creativeInvClassName
                or GlobalConstants.characterInvClassName or GlobalConstants.craftingInvClassName
                or GlobalConstants.mousecursorInvClassName or GlobalConstants.groundInvClassName) continue;
            if (!storage.HasOpened(player) || !storage.CanPlayerAccess(player, player.Entity.Pos)) continue;
            if (forPickup ? storage.PutLocked : storage.TakeLocked) continue;

            yield return storage;
        }
    }

    private static IEnumerable<ItemSlot> GetStorageSlots(IPlayer player, bool forPickup)
    {
        foreach (var inventory in GetPlayerStorage(player, forPickup))
        {
            foreach (var slot in inventory) yield return slot;
        }
    }

    private static ItemSlot? GetBestStorageSlot(IPlayer player, DummySlot source)
    {
        WeightedSlot? best = null;
        foreach (var inventory in GetPlayerStorage(player, true))
        {
            var candidate = inventory.GetBestSuitedSlot(source);
            if (candidate?.slot is null || !candidate.slot.CanTakeFrom(source)) continue;
            // Keep the first candidate on ties, just like the other priorities.
            if (best is null || candidate.weight > best.weight) best = candidate;
        }
        return best?.slot;
    }

    private static ItemSlot? GetFirstEmptySlot(IEnumerable<ItemSlot> slots, DummySlot target)
    {
        foreach (var slot in slots)
        {
            if (slot is { Empty: true } && slot.CanHold(target) && slot.CanTakeFrom(target)) return slot;
        }

        return null;
    }

    private static ItemSlot? GetSlotWithLeastItems(IEnumerable<ItemSlot> slots, ItemStack target)
    {
        ItemSlot? bestSlot = null;
        int lowestStackCount = int.MaxValue;
        foreach (var slot in slots)
        {
            if (slot is null || slot.Empty || !slot.CanTake() || !target.Collectible.Equals(slot.Itemstack, target, GlobalConstants.IgnoredStackAttributes)) continue;

            if (slot.StackSize < lowestStackCount)
            {
                lowestStackCount = slot.StackSize;
                bestSlot = slot;
            }
        }

        return bestSlot;
    }

    private static ItemSlot? GetClosestToFullItemSlot(IEnumerable<ItemSlot> slots, DummySlot source)
    {
        var target = source.Itemstack!;
        ItemSlot? bestSlot = null;
        int lowestMissingForFullSlot = int.MaxValue;
        foreach (var slot in slots)
        {
            if (slot is not { Empty: false } || !target.Collectible.Equals(slot.Itemstack, target, GlobalConstants.IgnoredStackAttributes)) continue;

            var missingForFullSlot = MissingForFullSlot(slot, target);
            if (missingForFullSlot > 0 && missingForFullSlot < lowestMissingForFullSlot && slot.CanTakeFrom(source))
            {
                lowestMissingForFullSlot = missingForFullSlot;
                bestSlot = slot;
            }
        }

        return bestSlot;
    }

    public static int MissingForFullSlot(ItemSlot sinkSlot, ItemStack target) => Math.Min(sinkSlot.GetRemainingSlotSpace(target), target.Collectible.MaxStackSize - sinkSlot.StackSize);
}
