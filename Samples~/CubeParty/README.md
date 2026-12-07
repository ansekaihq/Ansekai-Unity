# Cube Party

A small game for many players. Every player is a cube in one arena, the room drops glowing gems and the first cube on one gets the point. Others move smoothly on a timeline drawn a little behind the room, and the room checks every move.

`CubeParty.cs` makes everything at runtime, the `CubeParty` scene only holds the object it is on.

1. In the panel, turn on **Guest** in **Auth** of the game.
2. In **Rooms**, create a template called `cubes`, paste `cubes.luau` and switch the editor to **Kumi**, it draws the graph (`cubes.kumi.json` has it). Set the tick rate to 16, turn on **Players can open rooms** and **Close when it stays empty**, then publish it.
3. Open the `CubeParty` scene, select the `Cube Party` object, fill in `url` and the game key of the SDK page, and press play. In a scene of your own, put `CubeParty.cs` on an empty object instead. Run it twice and both cubes are in the same arena: press play in the editor and start a build next to it (**File > Build Profiles**, add the scene, **Build And Run**, then `open -n` the app again for a third player), or use **Window > Multiplayer > Multiplayer Play Mode** to run a second player from the same project.

Every run is a new guest, so the editor and the builds are different players. Turn off `New Player Each Run` in the script to keep the session of an earlier run.

WASD and the arrows move. The script reads the keys from the Input System when the project has it on, which is the default of Unity 6, and from the old Input Manager when it has that, so it runs with either setting of **Project Settings > Player > Active Input Handling**. It tints the material Unity gives a primitive, so it draws with the render pipeline of the project, URP, HDRP or the built in one, and the `Material` field of the script takes a material of your own if a pipeline gives the primitives none. It adds a camera and a light when the scene has none, keeps running when the window is behind another so two copies can play, and writes every step and every error on the screen.

The script shows what the SDK does: `await` on a call, `rooms.list_async` and `rooms.create_async` to find or open an arena, `rooms.join` with the events of the room, `Timeline` for the cubes of others and `room.input` twenty times a second for the moves.
