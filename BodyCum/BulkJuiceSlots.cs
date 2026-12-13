using Studio;

namespace BodyCum
{
    internal sealed partial class JuiceSurfaceEffects
    {
        internal bool TryGetAllSlotSelection(OCIChar actor, out bool allSelected)
        {
            allSelected = false;
            var character = actor?.charInfo;
            if (!character)
                return false;

            var accessories = Get(actor);
            var any = accessories?.AllAccessories == true;
            var complete = true;
            for (var group = 0; group < 2; group++)
            {
                var regularHair = group == 1;
                var hair = GetHairProfile(actor, regularHair);
                var count = (regularHair ? character.objHair : character.objAccessory)?.Length ?? 0;
                for (var slot = 0; slot < count; slot++)
                {
                    if (!TryGetHairSlot(character, slot, regularHair, out _, out var identity))
                        continue;
                    any = true;
                    if (hair == null || hair.Level == 0 || !hair.IsSlotSelected(slot, identity, regularHair))
                        complete = false;
                }
            }

            var clothes = GetClothes(actor);
            for (var slot = 0; slot < ClothesJuiceParts.SlotCount; slot++)
            {
                if (!ClothesJuiceParts.TryGet(character, slot, out _, out _))
                    continue;
                any = true;
                if (clothes == null || clothes.Level == 0 || !clothes.Slots.ContainsKey(slot))
                    complete = false;
            }

            var accessoryCount = character.objAccessory?.Length ?? 0;
            allSelected = any && complete && (accessoryCount == 0 || accessories?.AllAccessories == true);
            return any || accessoryCount > 0;
        }

        internal void SetAllSlots(OCIChar actor, bool enabled)
        {
            var character = actor?.charInfo;
            if (!character)
                return;

            // Changing selection keeps the existing transforms and surface references.
            if (!enabled)
            {
                Get(actor)?.SetAllAccessories(false);
                GetHairProfile(actor, true)?.Slots.Clear();
                GetClothes(actor)?.Slots.Clear();
                return;
            }

            Edit(actor).SetAllAccessories(true);
            var hairCount = character.objHair?.Length ?? 0;
            for (var slot = 0; slot < hairCount; slot++)
            {
                if (!TryGetHairSlot(character, slot, true, out _, out var identity))
                    continue;
                var profile = EditHairProfile(actor, true);
                profile.SetSlotSelected(slot, identity, true, true);
                if (profile.Level == 0)
                    profile.Level = 1;
            }

            for (var slot = 0; slot < ClothesJuiceParts.SlotCount; slot++)
            {
                if (!ClothesJuiceParts.TryGet(character, slot, out _, out var identity))
                    continue;
                var profile = EditClothes(actor);
                profile.Slots[slot] = identity;
                if (profile.Level == 0)
                    profile.Level = 1;
            }
        }
    }
}
