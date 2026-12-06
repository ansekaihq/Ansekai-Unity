# Cube Party

A small game for many players. Every player is a cube in one arena, the room drops glowing gems and the first cube on one gets the point. Others move smoothly on a timeline drawn a little behind the room, and the room checks every move.

`CubeParty.cs` makes everything at runtime, there is no scene to import.

1. In the panel, turn on **Guest** in **Auth** of the game.
2. In **Rooms**, create a template called `cubes`, paste `cubes.luau` and switch the editor to **Kumi**, it draws the graph (`cubes.kumi.json` has it). Set the tick rate to 16, turn on **Players can open rooms** and **Close when it stays empty**, then publish it.
3. Put `CubeParty.cs` on an empty object of an empty scene, fill in `url` and the game key of the SDK page, and press play. Run it twice, a build and the editor, and both cubes are in the same arena.

WASD moves. The script reads `Input.GetAxisRaw`, so **Project Settings > Player > Active Input Handling** must be **Input Manager (Old)** or **Both**.

The script shows what the SDK does: `await` on a call, `rooms.list_async` and `rooms.create_async` to find or open an arena, `rooms.join` with the events of the room, `Timeline` for the cubes of others and `room.input` twenty times a second for the moves.
