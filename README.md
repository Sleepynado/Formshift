# Formshift

A Dalamud plugin that turns your character into a minion, enemy, NPC, or mount on your client.

The change stays on your screen. Other players still see your real character. Revert puts your own look back.

## Install

This is not in the official plugin list. Add it as a custom Dalamud repository.

1. In game, open `/xlsettings`, then **Experimental**.
2. Under **Custom Plugin Repositories**, paste this link, click **+**, then save:

   `https://raw.githubusercontent.com/Sleepynado/Formshift/main/pluginmaster.json`

3. Open `/xlplugins`, find **Formshift**, and install it.
4. Open it with `/formshift`.

The plugin targets Dalamud API 15.

## Local install

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download).
2. From this folder, run `.\build.ps1`.
3. In game, open Dalamud settings with `/xlsettings`.
4. Open the Experimental tab and add this folder under Dev Plugin Locations:

   `plugin\bin\Release`

   Use the full path printed by the build script. The folder must contain `Formshift.dll` and `Formshift.json`.
5. Save settings, open `/xlplugins`, and enable Formshift.

After you rebuild, disable and enable the plugin, or restart the game.

## Use

1. Open `/formshift`.
2. Filter by Minions, Enemies, NPCs, or Mounts, or search by name.
3. Pick a form and press **Transform**.
4. Press **Revert** to return to your own look.

**Use the form's own size** keeps a minion small or a large enemy large. Turn that off to set a custom size.

The Animations tab plays that form's idle, walk, run, and any special animations the game has for its skeleton. Those clips belong to the new skeleton, so they do not stretch the way a player emote would. Click an animation to play it. Leave **Loop the selected animation** unchecked to play it once. Check it to keep looping. **Unstick** returns you to idle if an animation hangs.

Fox Kit has a **Sit** button on the Animations tab. The fox sits down, stays seated on the last frame, and goes back to its normal animations when you move.

The Animator tab lets you make a custom animation on the current form:

1. Transform into the form you want to pose.
2. Open **Animator** and press **Start posing**. The form's normal animation freezes.
3. Pick a bone, then use the turn and move sliders.
4. Set **Time**, then press **Add keyframe**. Repeat for each pose.
5. Press **Play** to preview. Check **Loop playback** to keep repeating. Leave loop unchecked to play once. **Hold last frame** keeps the ending pose. **Stop when I move** returns to the form's normal animations when you walk.
6. Name the clip and press **Save**. Saved clips stay on this PC and can be loaded later.

Custom animations are stored as JSON in the plugin config folder under `animations`. They pose the current skeleton on your client. They are not exported as game `.pap` files.

The form list uses the game's own icons. Minions and mounts have their item icons. Enemies and NPCs reuse an icon when they share a model with a minion, mount, or hunting log entry. Human NPCs usually have no portrait in the game data, so those rows show an empty frame. The icons are loaded from the game while the window is open. They are not packed into the plugin.

## What each form uses

- Minions and most enemies use a monster model swap.
- Demihuman NPCs and beastmen use that model plus their clothing.
- Human NPCs use race, face, and clothing. Some unique NPC faces may not stay on a player character.

Fox Kit is in the minion list. Its own animation pack has idle, two idle fidgets, and one movement loop.

## Limits

- Other players do not see the form.
- The camera and nameplate stay at player height unless size is changed.
- Player emotes, facial animations, and weapons do not map onto a minion body.
- Custom animator clips stay on your client and only pose bones that exist on the current form.
- Zone changes reapply the current form. Unloading the plugin reverts it.
