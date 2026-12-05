-- Example script mod (docs/MODDING.md, "Script mods"):
-- every dawn, if the village has fewer than 10 bread, notify the players and give 5 apples.

local LOW_BREAD = 10
local APPLES = 5

function on_day_start(day)
  local bread = game.stock("bread")
  if bread < LOW_BREAD then
    local added = game.give("apple", APPLES)
    game.notify("Tag " .. day .. ": Nur noch " .. bread .. " Brot im Lager – die Nachbarn bringen " .. added .. " Äpfel.")
  end
end
