using UnityEngine;
using LastSignal.Player;

namespace LastSignal.Interaction
{
    /// <summary>
    /// Contract for world objects the player can use via <see cref="Player.PlayerInteractor"/>.
    /// </summary>
    public interface IInteractable
    {
        string PromptText { get; }
        Transform InteractionTransform { get; }
        void Interact(PlayerInventory inventory);
    }
}
