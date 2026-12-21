-- Made by Kumi from a graph, change the graph instead: this code is written again on every save
local players = nil
local gems = nil

ansekai.start(function(ctx)
  local value3, value5, index6, value8, value9
  players = {}
  value3 = players
  gems = {}
  value5 = gems
  for index = 1, 6 do
    index6 = index
    value8 = math.random(-17, 17)
    value9 = math.random(-17, 17)
    rawset(gems, index6, vector.create(value8, 0.6, value9))
    ansekai.room.state.set((tostring("gems/") .. tostring(index6)), (gems)[index6])
  end
end)

ansekai.on("join", function(ctx, player)
  local value19
  value19 = math.random(0, 359)
  rawset(players, player, { hue = value19, score = 0, name = "Cube" })
end)

ansekai.on("leave", function(ctx, player)
  rawset(players, player, nil)
  ansekai.room.state.delete((tostring("players/") .. tostring(player)))
end)

ansekai.on("message", function(ctx, player, message)
  if ((((players)[player] ~= nil) and ((message)["kind"] == "hello")) and (string.len(tostring((message)["name"])) <= 16)) then
    rawset((players)[player], "name", tostring((message)["name"]))
  end
end)

ansekai.tick(function(ctx, seconds)
  local key48, value48, result49, key55, value55, value75, value76, result89
  for key, value in pairs(players) do
    key48, value48 = key, value
    result49 = ansekai.room.sync.position(key48)
    if (result49 ~= nil) then
      for key, value in pairs(gems) do
        key55, value55 = key, value
        if (((math.abs((result49.x - (value55)["x"])) < 1.1) and (math.abs((result49.z - (value55)["z"])) < 1.1)) and (result49.y < 1.6)) then
          rawset(value48, "score", ((value48)["score"] + 1))
          value75 = math.random(-17, 17)
          value76 = math.random(-17, 17)
          rawset(gems, key55, vector.create(value75, 0.6, value76))
          ansekai.room.state.set((tostring("gems/") .. tostring(key55)), (gems)[key55])
          ansekai.room.broadcast({ kind = "pick", by = key48, gem = key55, at = { x = (value55)["x"], y = (value55)["y"], z = (value55)["z"] } })
          result89 = ansekai.data.increment(key48, "gems", 1)
        end
      end
    end
    ansekai.room.state.set((tostring("players/") .. tostring(key48)), { hue = (value48)["hue"], score = (value48)["score"], name = (value48)["name"] })
  end
end)
