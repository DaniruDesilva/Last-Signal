using UnityEngine;
using LastSignal.Player;

namespace LastSignal.Interaction
{
    /// <summary>
    /// World pickup that implements <see cref="IInteractable"/>. Place on an object
    /// with a collider on the Interactable layer.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PickupItem : MonoBehaviour, IInteractable
    {
        [SerializeField] private ItemData itemData;
        [SerializeField] private string promptOverride;
        [SerializeField] private Transform interactionTransform;

        public string PromptText
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(promptOverride))
                {
                    return promptOverride;
                }

                string name = itemData != null ? itemData.DisplayName : "Item";
                return $"Press E to pick up {name}";
            }
        }

        public Transform InteractionTransform =>
            interactionTransform != null ? interactionTransform : transform;

        public void Interact(PlayerInventory inventory)
        {
            if (inventory == null || itemData == null)
            {
                return;
            }

            inventory.AddItem(itemData);
            gameObject.SetActive(false);
        }
    }
}
