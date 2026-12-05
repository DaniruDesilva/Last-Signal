using UnityEngine;
using TMPro;
using LastSignal.Player;

namespace LastSignal.UI
{
    /// <summary>
    /// Thin uGUI presenter: shows/hides a TMP prompt from <see cref="PlayerInteractor.OnPromptChanged"/>.
    /// Wire the interactor and TMP_Text in the Inspector. Optionally assign <see cref="promptRoot"/>
    /// to toggle a parent panel instead of the label alone.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class InteractionPromptUI : MonoBehaviour
    {
        [SerializeField] private PlayerInteractor interactor;
        [SerializeField] private TMP_Text promptLabel;
        [SerializeField] private GameObject promptRoot;

        private void Awake()
        {
            HidePrompt();
        }

        private void OnEnable()
        {
            if (interactor != null)
            {
                interactor.OnPromptChanged += HandlePromptChanged;
            }

            HidePrompt();
        }

        private void OnDisable()
        {
            if (interactor != null)
            {
                interactor.OnPromptChanged -= HandlePromptChanged;
            }

            HidePrompt();
        }

        private void HandlePromptChanged(string prompt)
        {
            if (string.IsNullOrEmpty(prompt))
            {
                HidePrompt();
                return;
            }

            if (promptLabel != null)
            {
                promptLabel.text = prompt;
            }

            SetPromptVisible(true);
        }

        private void HidePrompt()
        {
            if (promptLabel != null)
            {
                promptLabel.text = string.Empty;
            }

            SetPromptVisible(false);
        }

        private void SetPromptVisible(bool visible)
        {
            GameObject root = promptRoot != null
                ? promptRoot
                : promptLabel != null ? promptLabel.gameObject : null;

            if (root != null)
            {
                root.SetActive(visible);
            }
        }
    }
}
