# Use the built-in Combat Meter

The **Combat Meter** measures hits your character deals and receives, plus your own self-heals, from English combat messages visible in Guild Wars 2. It works independently of arcDPS. Extract the entire Windows x64 package and open **GW2Citadel.exe**. The meter uses the English text recognition component in Windows. If the meter reports that English optical character recognition is missing, install the English OCR language feature in Windows.

1. In Guild Wars 2, open a dedicated English combat chat tab. Enable outgoing and incoming damage and healing messages. Use windowed or borderless mode and keep the tab visible.
2. In Citadel, open **MORE > COMBAT METER** and select **Choose chat area**. Focus the game and drag a rectangle around the full width of the message text, tall enough to include several complete lines. Keep the typing box and tab labels outside the selection. Drag again to adjust it, then select **Use this area** or press **Enter**. **Escape** cancels.
3. Return to the game. The reader starts when you confirm a new area. On later launches, the panel shows the saved dimensions. Select **Start reading** to reuse them. **Stop reading** pauses the meter and keeps your totals. Select the area again if you move or resize the chat.

## Check it in game

Select **Reset totals**, return to the game and let Citadel take its first reading. Existing messages establish the starting point. Hit a target once. The first newly counted entry updates the totals immediately and shows the skill name. Later totals refresh every 30 seconds and when you switch back to Citadel. Compare **Dealt**, **Hits dealt** and **Biggest hit** to the new damage lines. While below full health, use a self-heal and compare **Self-healing** to its new chat line. Unchanged chat should leave the counts steady. Mumble Link supplies the separate **In combat** timer.

If Citadel reports **No readable text**, check that chat is visible and select a larger area around the text. If it reports **No supported combat messages**, Windows read text in the rectangle. Check that incoming and outgoing combat messages are enabled, then make a new hit. When the game loses focus, the panel shows the last reading status so you can inspect the result.

**Observed DPS** divides recognized outgoing damage by seconds spent reading chat, including idle time. The meter can miss lines that scroll away, unsupported message formats, and text Windows misreads. Squad damage, healing involving other players, and boon coverage require other data sources.
