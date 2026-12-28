using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Clothing;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using Verboten.Core;

namespace Verboten.Game
{
    public static class Drops
    {
        internal static bool ByClick(Thing target, Interactable part, Slot hand)
        {
            if (target is DisposableCardboardBox) return part.Action == InteractableType.Button1 && hand?.Get() != null;
            return target is Stackable stack && BySplit(stack, part.Action, hand);
        }

        internal static bool ByUse(DynamicThing item, Human user) =>
            item is SanitationStack stack && stack.Quantity > 1 && user.LeftHandSlot?.Get() != null && user.RightHandSlot?.Get() != null;

        internal static bool ByTool(DynamicThing carried, DynamicThing tool, Slot otherHand) =>
            tool is Wrench || (tool is Screwdriver && otherHand?.Get() != null) || (carried.ExitTool != null && carried.ExitTool.IsToolExit(tool as Tool));

        internal static bool ByMove(MoveToSlotMessage m) =>
            !m.Drag && ShedsBackpack(Thing.Find(m.ChildId) as DynamicThing, Protection.SlotOf(Thing.Find(m.ParentId), m.SlotId));

        internal static bool BySwap(SwapSlotsMessage m)
        {
            Thing holder = Thing.Find(m.ThingId1), otherHolder = Thing.Find(m.ThingId2);
            Slot slot = Protection.SlotOf(holder, m.SlotId1), otherSlot = Protection.SlotOf(otherHolder, m.SlotId2);
            DynamicThing item = ItemAt(slot, holder), other = ItemAt(otherSlot, otherHolder);
            if (item == null || other == null) return false;
            return slot == null || otherSlot == null || item.Joint != null || !Fits(item, otherSlot) || !Fits(other, slot);
        }

        private static bool BySplit(Stackable stack, InteractableType button, Slot hand)
        {
            var human = hand?.Parent?.RootParentHuman;
            int amount = button == InteractableType.Button1 && stack.Quantity > 1 ? 1 : button == InteractableType.Button2 ? stack.Quantity / 2 : 0;
            if (human == null || amount == 0) return false;
            Slot left = human.LeftHandSlot, right = human.RightHandSlot, own = stack.ParentSlot;
            if (own == left || own == right) return MessageRules.SplitFalls(amount, RoomIn(own == left ? right : left, stack), null);
            return MessageRules.SplitFalls(amount, RoomIn(hand, stack), RoomIn(hand == left ? right : left, stack));
        }

        private static int? RoomIn(Slot slot, Stackable stack)
        {
            var held = slot?.Get();
            if (held == null) return int.MaxValue;
            return held is Stackable same && same.PrefabHash == stack.PrefabHash && same.Quantity < same.MaxQuantity
                ? same.MaxQuantity - same.Quantity : (int?)null;
        }

        private static DynamicThing ItemAt(Slot slot, Thing holder) => slot?.Get() != null ? slot.Get() : holder as Item;

        private static bool Fits(DynamicThing item, Slot slot) => item.CanEnter(slot).Result && !ShedsBackpack(item, slot);

        private static bool ShedsBackpack(DynamicThing item, Slot slot) =>
            item is SuitBase && slot?.Parent is Human wearer && slot == wearer.SuitSlot && wearer.BackpackSlot?.Get() != null;
    }
}
