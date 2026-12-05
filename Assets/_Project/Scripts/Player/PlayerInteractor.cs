using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using LastSignal.Interaction;

namespace LastSignal.Player
{
    /// <summary>
    /// Scans nearby Interactable-layer colliders and interacts with the best target
    /// on New Input System E. Attach to PlayerArmature alongside <see cref="PlayerInventory"/>.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(PlayerInventory))]
    public sealed class PlayerInteractor : MonoBehaviour
    {
        private const int OverlapBufferSize = 32;
        private const float LookBias = 1.5f;

        [Header("Detection")]
        [SerializeField] private float interactRange = 3.0f;
        [SerializeField] private LayerMask interactableMask;
        [SerializeField] private QueryTriggerInteraction triggerInteraction = QueryTriggerInteraction.Collide;

        [Header("References")]
        [SerializeField] private PlayerInventory inventory;
        [SerializeField] private Transform cameraTransform;

        private readonly Collider[] _overlapBuffer = new Collider[OverlapBufferSize];
        private readonly Dictionary<EntityId, IInteractable> _interactableCache = new Dictionary<EntityId, IInteractable>();

        private IInteractable _currentTarget;
        private string _currentPrompt = string.Empty;

        public event Action<string> OnPromptChanged;

        public IInteractable CurrentTarget => _currentTarget;

        private void Awake()
        {
            if (inventory == null)
            {
                inventory = GetComponent<PlayerInventory>();
            }

            if (cameraTransform == null)
            {
                Camera mainCamera = Camera.main;
                if (mainCamera != null)
                {
                    cameraTransform = mainCamera.transform;
                }
            }

            if (interactableMask.value == 0)
            {
                interactableMask = LayerMask.GetMask("Interactable");
            }
        }

        private void Update()
        {
            ScanForInteractables();
            HandleInteractInput();
        }

        private void OnDisable()
        {
            ClearTargetAndPrompt();
        }

        /// <summary>
        /// Finds the best in-range interactable. Emits <see cref="OnPromptChanged"/> with
        /// <see cref="string.Empty"/> when none are active / in range.
        /// </summary>
        private void ScanForInteractables()
        {
            IInteractable best = FindBestInteractable();
            if (best == _currentTarget)
            {
                // Still ensure an empty prompt is published when there is no target.
                if (best == null)
                {
                    SetPrompt(string.Empty);
                }

                return;
            }

            _currentTarget = best;
            SetPrompt(best != null ? best.PromptText : string.Empty);
        }

        private IInteractable FindBestInteractable()
        {
            if (cameraTransform == null)
            {
                return null;
            }

            int hitCount = Physics.OverlapSphereNonAlloc(
                transform.position,
                interactRange,
                _overlapBuffer,
                interactableMask,
                triggerInteraction);

            IInteractable best = null;
            float bestScore = float.MaxValue;
            Vector3 camPos = cameraTransform.position;
            Vector3 camForward = cameraTransform.forward;

            for (int i = 0; i < hitCount; i++)
            {
                Collider hit = _overlapBuffer[i];
                if (hit == null)
                {
                    continue;
                }

                if (!TryResolveInteractable(hit, out IInteractable interactable))
                {
                    continue;
                }

                // Skip disabled / inactive interactables (e.g. just-picked-up items).
                if (interactable is Behaviour behaviour && !behaviour.isActiveAndEnabled)
                {
                    continue;
                }

                Transform targetTransform = interactable.InteractionTransform;
                if (targetTransform == null || !targetTransform.gameObject.activeInHierarchy)
                {
                    continue;
                }

                Vector3 toTarget = targetTransform.position - camPos;
                float distanceFromCamera = toTarget.magnitude;
                if (distanceFromCamera < 0.0001f)
                {
                    distanceFromCamera = 0.0001f;
                }

                float alignment = Vector3.Dot(camForward, toTarget / distanceFromCamera);
                // Lower score wins: closer and more aligned with look direction.
                float score = distanceFromCamera * (LookBias - alignment);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = interactable;
                }
            }

            return best;
        }

        private bool TryResolveInteractable(Collider hit, out IInteractable interactable)
        {
            EntityId id = hit.GetEntityId();
            if (_interactableCache.TryGetValue(id, out interactable))
            {
                // Cached miss or destroyed component.
                if (interactable == null)
                {
                    return false;
                }

                // Unity fake-null: destroyed MonoBehaviour.
                if (interactable is UnityEngine.Object unityObject && unityObject == null)
                {
                    _interactableCache.Remove(id);
                    interactable = null;
                    return false;
                }

                return true;
            }

            // Resolve once per collider (not every frame) — AGENTS.md forbids GetComponent in Update hot path.
            if (!hit.TryGetComponent(out interactable))
            {
                interactable = hit.GetComponentInParent<IInteractable>();
            }

            _interactableCache[id] = interactable;
            return interactable != null;
        }

        private void HandleInteractInput()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.eKey.wasPressedThisFrame)
            {
                return;
            }

            if (_currentTarget == null || inventory == null)
            {
                return;
            }

            _currentTarget.Interact(inventory);

            // Clear immediately so UI hides even before the next scan finds (or fails to find) a new target.
            ClearTargetAndPrompt();
            ScanForInteractables();
        }

        private void ClearTargetAndPrompt()
        {
            _currentTarget = null;
            _currentPrompt = string.Empty;
            OnPromptChanged?.Invoke(string.Empty);
        }

        private void SetPrompt(string prompt)
        {
            string normalized = prompt ?? string.Empty;
            if (_currentPrompt == normalized)
            {
                return;
            }

            _currentPrompt = normalized;
            OnPromptChanged?.Invoke(_currentPrompt);
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.35f);
            Gizmos.DrawWireSphere(transform.position, interactRange);
        }
#endif
    }
}
