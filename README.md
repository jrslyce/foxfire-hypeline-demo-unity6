# Foxfire Arena — Unity 6

This playable project includes Muxy Hypeline and the Foxfire viewer action catalog.

## Open and play

1. Open this project in Unity Hub with **Unity 6000.0.85f1**.
2. Open `Assets/Foxfire/Scenes/FoxfireArena.unity` and press Play.
3. Choose **Enter the Forest** for keyboard control or **AI Mode** to watch the fox play. Press Escape to pause.

In the pause menu, **Stop Game** ends the current run, hides live viewer actions and clears game information. Starting a new run restores the configured actions.

The local action simulator is available with F1. It is independent of Hypeline.

## Hypeline

The project references Muxy Hypeline 0.2.0 at commit `af79987920255427b488b5bbcff45a672fd6203c`. Unity Package Manager needs Git and network access on first import. See the [SDK guide](https://muxy.github.io/hypeline-unity/).

On the main menu, enter a Game ID and select **Production** or **Staging**. **Test Game ID** checks whether that ID is active on the selected Muxy service; this does not authenticate a channel. Enter a fresh six-character PIN from the Muxy Gateway extension for the same environment and select **Connect**. Disconnect before changing the ID or environment. The Game ID and environment are saved locally; PINs and tokens are not. **Stream Interactivity** opens the SDK’s Twitch panel, which shows connection details after sign-in.

During play, **F4** pauses the game and opens the same panel. **Close**, **Escape**, or **F4** returns to the menu. Use a fresh code after restarting the game. The AI and F1 simulator work offline.

After sign-in, select **All State** to fetch the state Muxy exposes to this session. Scroll to inspect the formatted JSON. **Refresh** fetches a new snapshot, **Copy JSON** copies the complete original response, and **Back** returns to the connection details. [Muxy All State API](https://docs.muxy.io/reference/viewer-state)

Edit the 17 viewer actions on the FoxfireHypeline prefab under Muxy Hypeline Manager → Game Actions. Each ID binds an entry to its gameplay effect, so you can reorder entries. Set State to Available to let gameplay control availability, or choose Hidden or Unavailable to keep an action off. Count is the stock for the play session (65535 means unlimited). Availability follows the existing gameplay, queue and cooldown rules; actions are unavailable while paused. The game publishes health, level and defeats. Completed actions show a six-second viewer alert and are accepted; rejected actions are refunded. The existing journal retains hashed transaction IDs and terminal outcomes in the application data directory to suppress replay. Keep that local journal across restarts. A crash between applying an effect and persisting its outcome, or between persistence and SDK acknowledgment, cannot be made atomic with this SDK; reconcile such transactions before using paid actions in production.

The local simulator is synthetic and does not test a Hypeline transaction. Verify package import, sign-in, a real viewer action, the alert, Game Info and transaction acknowledgment in both the Editor and the intended standalone player. Test network loss, repeated sessions and refunds before release. Keep PINs and authentication tokens out of source control, logs, and screenshots.

The other Unity version is available in [the companion repository](https://github.com/jrslyce/foxfire-hypeline-demo).
