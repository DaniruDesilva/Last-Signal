using System;
using System.Collections.Generic;
using UnityEngine;
using LastSignal.Interaction;

namespace LastSignal.Player
{
    /// <summary>
    /// Stores collected <see cref="ItemData"/> on the player. UI/Audio subscribe to
    /// <see cref="OnItemAdded"/>; gameplay never reaches into Canvas hierarchies.
    /// </summary>
    public sealed class PlayerInventory : MonoBehaviour
    {
        private readonly HashSet<ItemData> _items = new HashSet<ItemData>();

        public event Action<ItemData> OnItemAdded;

        public void AddItem(ItemData item)
        {
            if (item == null)
            {
                return;
            }

            if (!_items.Add(item))
            {
                return;
            }

            OnItemAdded?.Invoke(item);
        }

        public bool HasItem(ItemData item)
        {
            return item != null && _items.Contains(item);
        }

        public bool HasAllItems(IEnumerable<ItemData> requiredItems)
        {
            if (requiredItems == null)
            {
                return true;
            }

            foreach (ItemData item in requiredItems)
            {
                if (!HasItem(item))
                {
                    return false;
                }
            }

            return true;
        }

        public bool HasAllItems(params ItemData[] requiredItems)
        {
            return HasAllItems((IEnumerable<ItemData>)requiredItems);
        }
    }
}
