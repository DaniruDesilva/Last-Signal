using UnityEngine;

namespace LastSignal.Interaction
{
    /// <summary>
    /// ScriptableObject definition for a collectible / inventory item.
    /// Create via Assets > Create > Last Signal > Item Data.
    /// </summary>
    [CreateAssetMenu(menuName = "Last Signal/Item Data", fileName = "NewItemData")]
    public sealed class ItemData : ScriptableObject
    {
        [SerializeField] private string itemId;
        [SerializeField] private string displayName;
        [SerializeField, TextArea] private string description;
        [SerializeField] private Sprite icon;

        public string ItemId => itemId;
        public string DisplayName => displayName;
        public string Description => description;
        public Sprite Icon => icon;
    }
}
