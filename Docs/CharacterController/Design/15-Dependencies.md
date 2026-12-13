# 15 — Dependencies

Preference: **open source wherever possible**.

## Engine / project (already present)

| Package | Version | Use |
|---|---|---|
| Unity | 6000.0.78f1 | Engine |
| Universal Render Pipeline | 17.0.4 | Rendering |
| Input System | 1.19.0 | Player input, rebinding |
| AI Navigation | 2.0.17 | NPC path queries only (outside the sim) |
| Test Framework | 1.6.0 | Unit & determinism tests |
| Timeline | 1.8.12 | Not used by the controller |
| Kevin Iglesias Human Animations | (asset) | Prototype animations & humanoid models. Combat clips are in-place (no root motion), so code curves are the primary motion source (see 13) |

## To add

| Dependency | License | Use | Milestone |
|---|---|---|---|
| **Kinematic Character Controller** (Philippe St-Amand) | Unity Asset Store EULA (free, source included, **not** OSI open source) | Collision/motor layer behind `ICharacterMotor` | M1 |
| **Cinemachine 3** (Unity package) | Unity Companion License | Camera rigs | M1 |
| **Animation Rigging** (Unity package) | Unity Companion License | Foot IK, aim IK — injected into our own `PlayableGraph` (see 13) | M2 / M5 |
| **Fish-Net** (FirstGearGames) | Open source | Network adapter (prediction, reconciliation, observers / interest management) | M7 |

### Notes

- **KCC licensing**: acceptable because the project repository is private and source is not redistributed. The KCC folder is **gitignored, or kept in a private git submodule, from the first M1 commit**, so it can never be pushed to a public repository by accident. Replaceable alternatives: OpenKCC (MIT) or custom collide-and-slide — enabled by the `ICharacterMotor` abstraction.
- **Fish-Net install**: Package Manager → *Add package from git URL* → `https://github.com/FirstGearGames/FishNet.git?path=Assets/FishNet` (requires Git ≥ 2.14 on PATH). Officially supports Unity 6.
- **Fish-Net licensing (checked 2026-12-13)**: free Fish-Net is **Apache 2.0**, and **client-side prediction is free**. Pro-only features are Lag Compensation (ColliderRollback), Network Level of Detail, Automatic Code Stripping, NetworkTransform Extrapolation, NetworkAnimator synced parameters, and the Yak offline transport. Pro costs about €46 / $50 one-time on the Asset Store (Standard EULA, lifetime updates), or via GitHub Sponsors (from $4/month for Pro repository access).
  - **Relevance**: We **do** need lag compensation (favour-the-attacker melee, ranged claims, perfect-defense checks; see 01), but we implement it **ourselves** by rewinding our own `WorldState` snapshot ring. Fish-Net Pro's ColliderRollback is therefore **not** needed. Network LOD and code stripping are worth buying before MMO-scale tests. NetworkAnimator and Yak are not needed because the presenter is driven by sim state and the prototype runs its own local loop.
  - Still unconfirmed: Pro seat count / exact Pro license terms (ask FirstGearGames before purchase).
- **Not used**: Animancer (paid, closed source) — replaced by a custom Playables graph. Netcode for GameObjects (no built-in prediction), Netcode for Entities (requires full DOTS), Photon Fusion (CCU pricing, session-oriented).
