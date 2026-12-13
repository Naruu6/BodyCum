using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace BodyCum
{
    internal sealed class HairJuiceProfile
    {
        internal const int MinimumSize = 20;
        internal const int DefaultSize = 100;
        internal const int MaximumSize = 250;
        internal const int MaximumAccessorySize = 200;

        internal static int MaximumSizeFor(bool regularHair) => regularHair ? MaximumSize : MaximumAccessorySize;

        internal int Level;
        internal int Horizontal;
        internal int Vertical;
        internal int Size = DefaultSize;

        internal readonly Dictionary<int, string> Slots = new Dictionary<int, string>();
        private HashSet<int> _accessoryExclusions;
        internal HashSet<Transform> RestoredAccessoryRoots;

        internal bool AllAccessories => _accessoryExclusions != null;
        internal bool HasSelectedSlots => AllAccessories || Slots.Count != 0;
        internal bool HasValues => Level != 0 || Horizontal != 0 || Vertical != 0 || Size != DefaultSize || HasSelectedSlots;

        internal IEnumerable<int> SlotsToCheck(int slotCount) =>
            AllAccessories ? Enumerable.Range(0, slotCount) : (IEnumerable<int>)Slots.Keys;

        internal bool IsSlotSelected(int slot, string identity, bool regularHair)
        {
            if (regularHair)
                return Slots.TryGetValue(slot, out var asset) && asset == identity;
            return AllAccessories ? !_accessoryExclusions.Contains(slot) : Slots.ContainsKey(slot);
        }

        internal void SetSlotSelected(int slot, string identity, bool regularHair, bool selected)
        {
            if (!regularHair && AllAccessories)
            {
                if (selected)
                    _accessoryExclusions.Remove(slot);
                else
                    _accessoryExclusions.Add(slot);
            }
            else if (selected)
                Slots[slot] = identity;
            else
                Slots.Remove(slot);
        }

        internal void SetAllAccessories(bool selected)
        {
            Slots.Clear();
            _accessoryExclusions = selected ? new HashSet<int>() : null;
            if (selected && Level == 0)
                Level = 1;
        }

        internal HairJuiceProfile Copy()
        {
            var copy = new HairJuiceProfile { Level = Level, Horizontal = Horizontal, Vertical = Vertical, Size = Size };
            foreach (var entry in Slots)
                copy.Slots.Add(entry.Key, entry.Value);
            if (AllAccessories)
                copy._accessoryExclusions = new HashSet<int>(_accessoryExclusions);
            return copy;
        }

        internal byte[] Serialize() => SerializeSlots(Slots);

        internal byte[] SerializeAccessories(ChaControl character)
        {
            // Preserve the legacy asset IDs for empty selected slots and refresh the IDs of equipped items.
            var slots = AllAccessories ? new Dictionary<int, string>() : new Dictionary<int, string>(Slots);
            var count = character ? character.objAccessory?.Length ?? 0 : 0;
            foreach (var slot in SlotsToCheck(count))
            {
                if (IsSlotSelected(slot, null, false) && JuiceSurfaceEffects.TryGetAccessory(character, slot, out _, out var identity))
                    slots[slot] = identity;
            }
            return SerializeSlots(slots);
        }

        // This companion record preserves All ON and its exceptions for future accessories.
        internal byte[] SerializeAccessoryExclusions()
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write((byte)1);
                foreach (var slot in _accessoryExclusions.OrderBy(slot => slot))
                    writer.Write(slot);
                return stream.ToArray();
            }
        }

        internal void RestoreAccessoryExclusions(byte[] data)
        {
            if (data.Length == 0 || data[0] != 1 || (data.Length - 1) % sizeof(int) != 0)
                return;
            var exclusions = new HashSet<int>();
            using (var stream = new MemoryStream(data, false))
            using (var reader = new BinaryReader(stream))
            {
                stream.Position = 1;
                while (stream.Position < stream.Length)
                {
                    var slot = reader.ReadInt32();
                    if (slot < 0 || !exclusions.Add(slot))
                        return;
                }
            }
            _accessoryExclusions = exclusions;
        }

        private byte[] SerializeSlots(Dictionary<int, string> slots)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write((byte)1);
                writer.Write((byte)Level);
                writer.Write((sbyte)Horizontal);
                writer.Write((sbyte)Vertical);
                writer.Write((byte)Size);
                writer.Write(slots.Count);
                foreach (var entry in slots)
                {
                    writer.Write(entry.Key);
                    writer.Write(entry.Value);
                }
                return stream.ToArray();
            }
        }

        internal static HairJuiceProfile Deserialize(byte[] data, bool regularHair)
        {
            try
            {
                using (var stream = new MemoryStream(data, false))
                using (var reader = new BinaryReader(stream))
                {
                    if (reader.ReadByte() != 1)
                        return null;
                    var profile = new HairJuiceProfile
                    {
                        Level = reader.ReadByte(), Horizontal = reader.ReadSByte(), Vertical = reader.ReadSByte(), Size = reader.ReadByte()
                    };
                    var count = reader.ReadInt32();
                    if (profile.Level > 2 || Math.Abs(profile.Horizontal) > 100 || Math.Abs(profile.Vertical) > 100 ||
                        profile.Size < MinimumSize || profile.Size > MaximumSize || count < 0 || count > (stream.Length - stream.Position) / 6)
                        return null;
                    profile.Size = Math.Min(profile.Size, MaximumSizeFor(regularHair));
                    for (var i = 0; i < count; i++)
                    {
                        var slot = reader.ReadInt32();
                        var asset = reader.ReadString();
                        if (slot < 0 || asset.Length == 0 || profile.Slots.ContainsKey(slot))
                            return null;
                        profile.Slots.Add(slot, asset);
                    }
                    return stream.Position == stream.Length ? profile : null;
                }
            }
            catch (IOException) { return null; }
            catch (FormatException) { return null; }
        }
    }
}
