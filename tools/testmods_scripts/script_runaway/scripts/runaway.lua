-- Example of a broken script mod: an endless loop. The sandbox stops it after its instruction budget
-- (100 000 steps per call), switches the script off and shows a German message; the game goes on.

function on_day_start(day)
  local n = 0
  while true do
    n = n + 1
  end
end
