# Assets/ThirdParty

## Kinematic Character Controller (KCC)

KCC (Philippe St-Amand) is distributed under the Unity Asset Store EULA. **Never commit it.**
`Assets/ThirdParty/KinematicCharacterController/` and its `.meta` are gitignored (AGENTS.md, Design/15).

### Setup on a new machine

1. Import *Kinematic Character Controller* from the Asset Store so that it ends up in
   `Assets/ThirdParty/KinematicCharacterController/` (`Core/`, `Examples/`, `ExampleCharacter/`, `Walkthrough/`).
2. KCC ships without assembly definitions, but `Game.Character.Motor.KCC` references the assembly
   `KinematicCharacterController`. Copy the tracked templates from `KCC-Setup~/` (the `~` hides the folder from Unity):

   ```sh
   cp "Assets/ThirdParty/KCC-Setup~/KinematicCharacterController.asmdef" \
      Assets/ThirdParty/KinematicCharacterController/Core/
   cp "Assets/ThirdParty/KCC-Setup~/KinematicCharacterController.Editor.asmdef" \
      Assets/ThirdParty/KinematicCharacterController/Core/Editor/
   ```

   Until both files exist the project has compile errors (Unity may offer Safe Mode; you can copy the files from outside
   Unity and then leave Safe Mode). Once the project compiles, `Tools > Character > Setup KCC Assembly` (and an
   `[InitializeOnLoad]` check in `Game.Character.Editor`) recreate missing or outdated asmdefs automatically, e.g. after
   re-importing or upgrading KCC.
3. No KCC source file is edited. The KCC examples stay in `Assembly-CSharp`, which references the new
   auto-referenced asmdef.
