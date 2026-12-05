# Last Signal — Agent Rules (Unity 6 URP)

Stack: **Unity 6** · **URP** · **C#** · **New Input System** · **uGUI (Canvas)** for HUD and menus.

## Architecture

- Follow **SOLID**. Prefer small, single-responsibility components over god classes.
- Put item definitions and tunable config in **ScriptableObjects** under `Assets/_Project/ScriptableObjects/`.
- Decouple UI and Audio from gameplay with **C# events** (or Action callbacks). UI/Audio subscribe; gameplay never reaches into Canvas or AudioSource hierarchies directly.
- Wire references with **`[SerializeField] private`** fields in the Inspector. Do not use public fields for wiring.

## Performance & lookups

- Never call `GameObject.Find`, `FindObjectOfType`, `FindAnyObjectByType`, or `GetComponent` / `GetComponentInChildren` / `GetComponentInParent` inside `Update`, `FixedUpdate`, or `LateUpdate`.
- Cache components in `Awake`/`Start` or via `[SerializeField]` references.

## Input & UI

- Use the **New Input System** only (no legacy `Input.` APIs).
- Build HUD and menus with **uGUI (Canvas)**. Keep UI scripts thin; react to gameplay events.

## Project layout

Place new work under `Assets/_Project/`:

| Folder | Purpose |
|--------|---------|
| `Scripts/Core` | Shared systems, bootstrap, utilities |
| `Scripts/Player` | Player movement, input, state |
| `Scripts/Interaction` | Interactables, prompts, use flows |
| `Scripts/AI` | NPC / enemy behaviour |
| `Scripts/Radio` | Radio / signal gameplay |
| `Scripts/UI` | HUD and menu presenters |
| `Prefabs` | Prefabs |
| `Scenes` | Game scenes |
| `ScriptableObjects` | Item and config assets |
| `Art` | Meshes, materials, textures |
| `Audio` | Clips and mixers |
