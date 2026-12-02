using System;
using System.Collections.Generic;
using System.Collections;
using System.Security.Cryptography;
using System.Text;
using MuxyHypeline;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.Networking;

namespace Foxfire
{
public sealed class HypelineGateway : MonoBehaviour, IViewerInteractionGateway
{
    [SerializeField] Button menuButton;
    [SerializeField] Text connectionDetails;
    ArenaController arena;
    LocalSimulatorGateway local;
    MuxyHypelineMenu menu;
    MuxyHypelineManager manager;
    HypelineAllStateView allState;
    string idCheckStatus = "Check the Game ID with Muxy before connecting.";
    string loginStatus = "Offline";
    bool pendingAuth;
    float authStartedAt;
    int idCheckVersion;
    string textSignature, alert;
    float alertUntil;
    readonly Dictionary<string, GameActionUsed> pending = new Dictionary<string, GameActionUsed>();
    readonly GameAction[] enabledActions = new GameAction[Actions.Count];
    public event Action<ActionRequest> Requested;
    public string Status { get { return manager.IsAuthenticated() ? "Connected" : loginStatus == "Connected" ? "Disconnected" : loginStatus; } }
    public string GameId { get { return manager.GameID; } }
    public string IdCheckStatus { get { return idCheckStatus; } }
    public bool HasSession { get { return pendingAuth || manager.IsAuthenticated(); } }
    public bool IsStaging { get { return manager.Stage == Stage.Staging; } }
    public void InvalidateGameIdCheck() { idCheckVersion++; idCheckStatus = "Check the Game ID with Muxy before connecting."; }
    public bool IsPanelOpen { get { return menu.IsPanelOpen; } }
    public bool Ready { get { return true; } } // Local simulation remains usable offline.
    public bool IsSimulation { get { return true; } }

    public void Initialize(ArenaController owner, LocalSimulatorGateway simulator)
    {
        arena = owner;
        local = simulator;
        local.Requested += Forward;
        menu = GetComponent<MuxyHypelineMenu>();
        manager = menu.HypelineManager;
        manager.GameID = HypelineGameId.Normalize(PlayerPrefs.GetString("Foxfire.Hypeline.GameId", manager.GameID));
        manager.Stage = PlayerPrefs.GetInt("Foxfire.Hypeline.Staging", manager.Stage == Stage.Staging ? 1 : 0) == 1 ? Stage.Staging : Stage.Production;
        manager.ResetConnection();
        allState = GetComponent<HypelineAllStateView>();
        manager.OnAuthentication.AddListener(ShowConnectionDetails);
        manager.OnAnyGameActionUsed.AddListener(Receive);
        menu.OnPanelOpened.AddListener(PanelOpened);
        menu.OnPanelClosed.AddListener(PanelClosed);
        // The arena can also boot in an empty scene with its fallback menu.
        if (FindFirstObjectByType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule)).transform.SetParent(transform);
        for (int i = 0; i < enabledActions.Length; i++)
        {
            GameAction action = manager.FindGameAction(Actions.Ids[i]);
            if (action != null && action.State == GameActionState.Available)
                enabledActions[i] = action;
        }
    }
    void ShowConnectionDetails(AuthenticationResponse response)
    {
        pendingAuth = false;
        if (response.HasError)
        {
            loginStatus = "Authentication failed. Request a fresh PIN.";
            allState.ClearSession();
            if (connectionDetails != null) connectionDetails.text = string.Empty;
            return;
        }
        loginStatus = "Connected";
        textSignature = null;
        if (arena.Dispatcher != null) Publish(arena.Game, arena.Dispatcher);
        string extensionId = GetExtensionClientId(manager.GameID);
        allState.SetSession(manager.Stage, extensionId, response.JWT);
        if (connectionDetails == null) return;
        string channel = string.IsNullOrWhiteSpace(response.TwitchUsername) ? "Unavailable" : response.TwitchUsername.Trim();
        connectionDetails.text = $"Game ID: {manager.GameID}\nTwitch channel: {channel}\nEnvironment: {manager.Stage}\nExtension ID: {extensionId}";
    }
    public void SetStage(bool staging)
    {
        if (HasSession || IsStaging == staging) return;
        manager.Stage = staging ? Stage.Staging : Stage.Production;
        PlayerPrefs.SetInt("Foxfire.Hypeline.Staging", staging ? 1 : 0);
        manager.ResetConnection();
        InvalidateGameIdCheck();
    }
    public void CheckGameId(string input)
    {
        string id = HypelineGameId.Normalize(input);
        int version = ++idCheckVersion;
        if (!HypelineGameId.IsValidFormat(id)) { idCheckStatus = "Invalid Game ID format."; return; }
        if (HasSession && id != manager.GameID) { idCheckStatus = "Disconnect before changing the Game ID."; return; }
        if (!HasSession && id != manager.GameID) { manager.GameID = id; manager.ResetConnection(); }
        PlayerPrefs.SetString("Foxfire.Hypeline.GameId", id);
        idCheckStatus = "Checking Game ID with Muxy...";
        StartCoroutine(CheckGameIdRequest(id, manager.Stage, version));
    }
    [Serializable] sealed class GameIdLookup { public string game_id, status; }
    IEnumerator CheckGameIdRequest(string id, Stage stage, int version)
    {
        using (var request = UnityWebRequest.Get(HypelineGameId.PublicLookupUrl(id, stage)))
        {
            request.timeout = 10;
            yield return request.SendWebRequest();
            if (version != idCheckVersion) yield break;
            if (request.responseCode == 404) { idCheckStatus = "Game ID not found at Muxy."; yield break; }
            if (request.result != UnityWebRequest.Result.Success)
            { idCheckStatus = request.responseCode > 0 ? "Muxy returned HTTP " + request.responseCode + "." : "Could not reach Muxy. Check your internet connection."; yield break; }
            GameIdLookup result;
            try { result = JsonUtility.FromJson<GameIdLookup>(request.downloadHandler.text); }
            catch (Exception) { idCheckStatus = "Muxy returned an unexpected response."; yield break; }
            if (result == null || result.game_id != id || string.IsNullOrEmpty(result.status))
            { idCheckStatus = "Muxy returned an unexpected response."; yield break; }
            idCheckStatus = result.status == "active" ? "Muxy reachable · Game ID active (not a channel login)." : "Muxy reachable · Game ID is " + result.status + ".";
        }
    }
    public void ConnectFromMenu(string input, string pin)
    {
        if (HasSession) return;
        string id = HypelineGameId.Normalize(input);
        if (!HypelineGameId.IsValidFormat(id) || string.IsNullOrWhiteSpace(pin) || pin.Trim().Length != 6)
        { loginStatus = "Enter a valid Game ID and six-character PIN."; return; }
        if (manager.GameID != id) { manager.GameID = id; manager.ResetConnection(); }
        PlayerPrefs.SetString("Foxfire.Hypeline.GameId", id);
        pendingAuth = true;
        authStartedAt = Time.realtimeSinceStartup;
        loginStatus = "Authenticating...";
        try { manager.AuthenticateWithPIN(pin.Trim()); }
        catch (Exception) { pendingAuth = false; loginStatus = "Could not start connection."; }
    }
    public void DisconnectFromMenu()
    {
        if (arena.Dispatcher != null) arena.Dispatcher.CancelQueued("disconnected");
        if (manager.IsAuthenticated()) manager.Deauthenticate(); else manager.ResetConnection();
        pendingAuth = false; loginStatus = "Offline"; allState.ClearSession();
    }
    static string GetExtensionClientId(string gameId)
    {
        // The native SDK puts the PIN request's client_id at the end of its endpoint
        // for both stages. This local lookup does not start a transport.
        using (var sdk = new SDK(gameId))
        {
            string endpoint = sdk.GetProductionURL();
            int separator = endpoint.LastIndexOf('/');
            if (separator < 0 || separator == endpoint.Length - 1) return "Unavailable";
            return endpoint.Substring(separator + 1);
        }
    }
    void LateUpdate()
    {
        if (pendingAuth && Time.realtimeSinceStartup - authStartedAt > 30f)
        {
            manager.ResetConnection();
            pendingAuth = false;
            loginStatus = "Connection timed out. Request a fresh PIN.";
        }
        // The SDK resets its session on disconnect without raising OnAuthentication.
        if (connectionDetails != null && connectionDetails.isActiveAndEnabled && connectionDetails.text.Length > 0 &&
            (manager == null || !manager.IsAuthenticated()))
            connectionDetails.text = string.Empty;
    }
    void Forward(ActionRequest request) { if (Requested != null) Requested(request); }
    public void Tick() { }
    public void SetMenuVisible(bool visible) { menuButton.gameObject.SetActive(visible); }
    public void OpenPanel() { menu.OpenPanel(); }
    public void ClosePanel() { menu.ClosePanel(); }
    void PanelOpened()
    {
        menuButton.interactable = false;
        arena.SetMenuInteractable(false);
    }
    void PanelClosed()
    {
        menuButton.interactable = true;
        arena.SetMenuInteractable(true);
    }
    static string Key(string value)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value ?? ""))).Replace("-", "").ToLowerInvariant();
    }
    void Receive(GameActionUsed used)
    {
        if (used == null || string.IsNullOrEmpty(used.TransactionID)) return;
        string receipt = "hypeline-" + Key(used.TransactionID);
        // The SDK does not deduplicate acknowledgments. A terminal replay must not
        // apply the effect or send a second, potentially contradictory completion.
        if (arena.Dispatcher.Journal.Find(receipt) != null) return;
        if (pending.ContainsKey(receipt)) return;
        pending.Add(receipt, used);
        int index = Array.IndexOf(Actions.Ids, used.ActionID);
        GameAction action = index >= 0 ? enabledActions[index] : null;
        if (action == null || action.Count == 0 || arena.InteractionPaused || string.IsNullOrEmpty(used.UserID))
        { SendReceipt(new Receipt(receipt, "rejected", "unavailable")); return; }
        // Republishing availability also sends the remaining stock to Hypeline.
        if (action.Count < GameAction.InfiniteCount) action.Count--;
        Forward(new ActionRequest { receiptId = receipt, sessionId = "hypeline-" + Key(used.UserID),
            actionId = Actions.Scoped(arena.Game.RunId, (ActionKind)index), displayName = used.Username });
    }
    public void Publish(Simulation game, InteractionDispatcher dispatcher)
    {
        bool changed = false;
        for (int i = 0; i < Actions.Count; i++)
        {
            var action = enabledActions[i];
            if (action == null) continue;
            var state = arena.RunStopped ? GameActionState.Hidden :
                action.Count > 0 && !arena.InteractionPaused && dispatcher.Availability((ActionKind)i) == null
                ? GameActionState.Available : GameActionState.Unavailable;
            if (action.State == state) continue;
            action.State = state;
            changed = true;
        }
        if (changed) manager.SubmitGameActions();
        if (arena.RunStopped)
        {
            if (textSignature != "stopped") { manager.ClearGameTexts(); manager.SubmitGameTexts(); textSignature = "stopped"; }
            return;
        }
        string health = Mathf.CeilToInt(game.HP) + " / " + Mathf.CeilToInt(game.MaxHP);
        string text = health + "|" + game.Level + "|" + game.Kills;
        if (text != textSignature)
        {
            manager.ClearGameTexts();
            manager.AddGameText(new GameText { Label = "Health", Value = health, Icon = "fa-solid:heart" });
            manager.AddGameText(new GameText { Label = "Level", Value = (game.Level + 1).ToString(), Icon = "fa-solid:star" });
            manager.AddGameText(new GameText { Label = "Defeated", Value = game.Kills.ToString(), Icon = "fa-solid:skull" });
            manager.SubmitGameTexts();
            textSignature = text;
        }
    }
    public void SendReceipt(Receipt receipt)
    {
        GameActionUsed used;
        if (!pending.TryGetValue(receipt.id, out used)) { local.SendReceipt(receipt); return; }
        if (receipt.status == "queued") return;
        pending.Remove(receipt.id);
        if (manager == null || !manager.IsAuthenticated()) return;
        if (receipt.status == "executed")
        {
            manager.AcceptGameAction(used, "Action played in Foxfire Arena.");
            alert = Actions.ViewerName(used.Username) + " sent " + manager.FindGameAction(used.ActionID).Name;
            alertUntil = Time.unscaledTime + 6;
        }
        else manager.RefundGameAction(used, "Action unavailable: " + receipt.reason);
    }
    public void Dispose()
    {
        if (arena.Dispatcher != null) arena.Dispatcher.CancelQueued("disconnected");
        if (manager != null)
        {
            manager.OnAuthentication.RemoveListener(ShowConnectionDetails);
            manager.OnAnyGameActionUsed.RemoveListener(Receive);
        }
        if (menu != null)
        {
            menu.OnPanelOpened.RemoveListener(PanelOpened);
            menu.OnPanelClosed.RemoveListener(PanelClosed);
        }
        local.Requested -= Forward;
        local.Dispose();
        pending.Clear();
        Requested = null;
    }
    void OnGUI()
    {
        if (arena == null || IsPanelOpen) return;
        GUI.matrix = Matrix4x4.identity;
        if (!string.IsNullOrEmpty(alert) && Time.unscaledTime < alertUntil)
            GUI.Box(new Rect(Screen.width - 430, 20, 410, 70), "VIEWER ACTION\n" + alert);
        if (!arena.InteractionPaused) GUI.Box(new Rect(10, 10, 155, 28), "F4: Hypeline");
    }
}
}
