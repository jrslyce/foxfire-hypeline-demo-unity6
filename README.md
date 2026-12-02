# Foxfire Arena — Unity 6

This playable project includes Muxy Hypeline and the Foxfire viewer action catalog.

## Open and play

1. Open this project in Unity Hub with **Unity 6000.0.85f1**.
2. Open `Assets/Foxfire/Scenes/FoxfireArena.unity` and press Play.
3. Choose **Enter the Forest** for keyboard control or **AI Mode** to watch the fox play. Press Escape to pause.

In the pause menu, **Stop Game** ends the current run and returns to the start menu. It clears the published Hypeline actions and game information while keeping the connection open; starting a new run publishes them again.

The local action simulator is available with F1. It is independent of Hypeline.

## Hypeline

The project references Muxy Hypeline 0.2.0 at commit `af79987920255427b488b5bbcff45a672fd6203c`. Unity Package Manager needs Git and network access on first import. See the [SDK guide](https://muxy.github.io/hypeline-unity/).

On the main menu, enter a Game ID and select **Production** or **Staging**. **Test Game ID** contacts the corresponding Muxy portal and checks whether the ID is active; this does not authenticate a Twitch channel. To connect, enter a fresh six-character PIN from the active Muxy Gateway extension for the same environment and select **Connect**. The channel status reports whether authentication succeeded. Disconnect before changing environments or Game IDs. The last Game ID and environment are saved locally; PINs and tokens are not. `gamelink-testing` is a shared sample ID; use your own for release. The F4 panel remains available during play, and the AI and F1 simulator work without a connection.

The extension receives the 17 existing Foxfire actions, descriptions and help/hinder categories. Availability follows the existing gameplay, queue and cooldown rules; actions are unavailable while paused. The game publishes health, level and defeats. Completed actions show a six-second viewer alert and are accepted; rejected actions are refunded. The existing journal retains hashed transaction IDs and terminal outcomes in the application data directory to suppress replay. Keep that local journal across restarts. A crash between applying an effect and persisting its outcome, or between persistence and SDK acknowledgment, cannot be made atomic with this SDK; reconcile such transactions before using paid actions in production.

The local simulator is synthetic and does not test a Hypeline transaction. Verify package import, sign-in, a real viewer action, the alert, Game Info and transaction acknowledgment in both the Editor and the intended standalone player. Test network loss, repeated sessions and refunds before release. PINs and tokens should never be committed or included in logs or screenshots.

The other Unity version is available in [the companion repository](https://github.com/jrslyce/foxfire-hypeline-demo).
