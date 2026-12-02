using System;
using System.Collections.Generic;
using System.Collections;
using System.Security.Cryptography;
using System.Text;
using MuxyHypeline;
using UnityEngine;
using UnityEngine.Networking;

namespace Foxfire
{
// One owner for the SDK and the existing local simulator. No credentials are persisted.
public sealed class HypelineGateway : MonoBehaviour, IViewerInteractionGateway
{
    ArenaController arena;
    LocalSimulatorGateway local;
    SDK sdk;
    string gameId = "gamelink-testing", pin = "", status = "Offline";
    string idCheckStatus = "Check the Game ID with Muxy before connecting.";
    int idCheckVersion;
    bool staging;
    bool panel, pendingAuth;
    string actionSignature, textSignature, alert;
    float alertUntil;
    readonly Dictionary<string, GameActionUsed> pending = new Dictionary<string, GameActionUsed>();
    public event Action<ActionRequest> Requested;
    public string Status { get { return status; } }
    public string GameId { get { return gameId; } }
    public string IdCheckStatus { get { return idCheckStatus; } }
    public bool HasSession { get { return sdk != null; } }
    public bool IsStaging { get { return staging; } }
    public void InvalidateGameIdCheck()
    {
        idCheckVersion++;
        idCheckStatus = "Check the Game ID with Muxy before connecting.";
    }
    public bool Ready { get { return true; } } // Local simulation remains usable offline.
    public bool IsSimulation { get { return true; } }

    public void Initialize(ArenaController owner, LocalSimulatorGateway simulator)
    {
        arena = owner;
        local = simulator;
        gameId = HypelineGameId.Normalize(PlayerPrefs.GetString("Foxfire.Hypeline.GameId", "gamelink-testing"));
        staging = PlayerPrefs.GetInt("Foxfire.Hypeline.Staging", 0) == 1;
        local.Requested += Forward;
    }
    public void SetStage(bool useStaging)
    {
        if (sdk != null || staging == useStaging) return;
        staging = useStaging;
        PlayerPrefs.SetInt("Foxfire.Hypeline.Staging", staging ? 1 : 0);
        InvalidateGameIdCheck();
    }
    public void CheckGameId(string input)
    {
        string id = HypelineGameId.Normalize(input);
        int version = ++idCheckVersion;
        if (!HypelineGameId.IsValidFormat(id))
        { idCheckStatus = "Invalid ID: use 3–64 lowercase letters, numbers and single hyphens."; return; }
        if (sdk != null && id != gameId)
        { idCheckStatus = "Disconnect before changing the Game ID."; return; }
        gameId = id;
        PlayerPrefs.SetString("Foxfire.Hypeline.GameId", id);
        idCheckStatus = "Checking Game ID with Muxy...";
        StartCoroutine(CheckGameIdRequest(id, version));
    }
    [Serializable] sealed class GameIdLookup { public string game_id, status; }
    IEnumerator CheckGameIdRequest(string id, int version)
    {
        using (var request = UnityWebRequest.Get(HypelineGameId.PublicLookupUrl(id, staging ? Stage.Staging : Stage.Production)))
        {
            request.timeout = 10;
            yield return request.SendWebRequest();
            if (version != idCheckVersion) yield break;
            if (request.responseCode == 404) { idCheckStatus = "Game ID not found at Muxy."; yield break; }
            if (request.result != UnityWebRequest.Result.Success)
            { idCheckStatus = request.responseCode > 0 ? "Muxy returned HTTP " + request.responseCode + "." :
                "Could not reach Muxy. Check your internet connection."; yield break; }
            GameIdLookup result;
            try { result = JsonUtility.FromJson<GameIdLookup>(request.downloadHandler.text); }
            catch (Exception) { idCheckStatus = "Muxy returned an unexpected response."; yield break; }
            if (result == null || result.game_id != id || string.IsNullOrEmpty(result.status))
            { idCheckStatus = "Muxy returned an unexpected response."; yield break; }
            idCheckStatus = result.status == "active" ? "Muxy reachable · Game ID active (not a channel login)." :
                "Muxy reachable · Game ID is " + result.status + ".";
        }
    }
    public void ConnectFromMenu(string input, string enteredPin)
    {
        string id = HypelineGameId.Normalize(input);
        if (sdk != null) { status = "Disconnect before changing the connection."; return; }
        if (!HypelineGameId.IsValidFormat(id)) { status = "Enter a valid Game ID."; return; }
        gameId = id;
        PlayerPrefs.SetString("Foxfire.Hypeline.GameId", id);
        pin = enteredPin ?? "";
        Connect();
    }
    public void DisconnectFromMenu() { Disconnect(); status = "Offline"; }
    void Forward(ActionRequest request) { if (Requested != null) Requested(request); }
    public void Tick() { }
    void Update()
    {
        if (Input.GetKeyDown(KeyCode.F4)) panel = !panel;
        if (sdk != null) sdk.Update();
    }
    void Connect()
    {
        if (sdk != null || pendingAuth) return;
        string id = HypelineGameId.Normalize(gameId);
        if (!HypelineGameId.IsValidFormat(id) || pin.Trim().Length != 6)
        { status = "Enter a Game ID and a six-character PIN."; return; }
        try
        {
            sdk = new SDK(id);
            if (staging) sdk.RunInStaging(); else sdk.RunInProduction();
            pendingAuth = true;
            status = "Authenticating...";
            sdk.AuthenticateWithPIN(pin.Trim(), response =>
            {
                pendingAuth = false;
                pin = "";
                if (response.HasError) { status = "Authentication failed. Disconnect and try a fresh PIN."; return; }
                sdk.OnGameActionUsed(Receive);
                sdk.SetGameMetadata(new GameMetadata { Name = "Foxfire Arena", Logo = "", Theme = "default" });
                status = "Connected";
                actionSignature = textSignature = null;
            });
        }
        catch (Exception e) { status = "Hypeline unavailable (" + e.GetType().Name + ")."; Disconnect(); }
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
        if (index < 0 || arena.InteractionPaused || string.IsNullOrEmpty(used.UserID))
        { SendReceipt(new Receipt(receipt, "rejected", "unavailable")); return; }
        Forward(new ActionRequest { receiptId = receipt, sessionId = "hypeline-" + Key(used.UserID),
            actionId = Actions.Scoped(arena.Game.RunId, (ActionKind)index), displayName = used.Username });
    }
    public void Publish(Simulation game, InteractionDispatcher dispatcher)
    {
        if (sdk == null || !sdk.IsAuthenticated) return;
        // An explicitly stopped run has no live catalog or game info. Retain
        // the connection so starting another run can publish them again.
        if (arena.RunStopped)
        {
            if (actionSignature != "stopped") { sdk.SetGameActions(new GameAction[0]); actionSignature = "stopped"; }
            if (textSignature != "stopped") { sdk.SetGameTexts(new GameText[0]); textSignature = "stopped"; }
            return;
        }
        var actions = new GameAction[Actions.Count];
        var signature = new StringBuilder();
        for (int i = 0; i < actions.Length; i++)
        {
            ActionKind kind = (ActionKind)i;
            bool available = !arena.InteractionPaused && dispatcher.Availability(kind) == null;
            signature.Append(available ? '1' : '0');
            var action = new GameAction { ID = Actions.Ids[i], Name = Actions.Label(kind),
                Description = Actions.Description(kind), Icon = "fa-solid:star", Impact = 1,
                Category = Actions.Category(kind) == "hinder" ? GameActionCategory.Hinder :
                    Actions.Category(kind) == "help" ? GameActionCategory.Help : GameActionCategory.Neutral,
                State = available ? GameActionState.Available : GameActionState.Unavailable,
                Count = GameAction.InfiniteCount, OnGameActionUsed = new MuxyHypelineGameActionUsedEvent() };
            actions[i] = action;
        }
        string next = signature.ToString();
        if (next != actionSignature) { sdk.SetGameActions(actions); actionSignature = next; }
        string health = Mathf.CeilToInt(game.HP) + " / " + Mathf.CeilToInt(game.MaxHP);
        string text = health + "|" + game.Level + "|" + game.Kills;
        if (text != textSignature)
        {
            sdk.SetGameTexts(new[] { new GameText { Label = "Health", Value = health, Icon = "fa-solid:heart" },
                new GameText { Label = "Level", Value = (game.Level + 1).ToString(), Icon = "fa-solid:star" },
                new GameText { Label = "Defeated", Value = game.Kills.ToString(), Icon = "fa-solid:skull" } });
            textSignature = text;
        }
    }
    public void SendReceipt(Receipt receipt)
    {
        GameActionUsed used;
        if (!pending.TryGetValue(receipt.id, out used)) { local.SendReceipt(receipt); return; }
        if (receipt.status == "queued") return;
        pending.Remove(receipt.id);
        if (sdk == null) return;
        if (receipt.status == "executed")
        {
            sdk.AcceptGameAction(used, "Action played in Foxfire Arena.");
            int index = Array.IndexOf(Actions.Ids, used.ActionID);
            alert = Actions.ViewerName(used.Username) + " sent " + (index < 0 ? "an action" : Actions.Label((ActionKind)index));
            alertUntil = Time.unscaledTime + 6;
        }
        else sdk.RefundGameAction(used, "Action unavailable: " + receipt.reason);
    }
    void Disconnect()
    {
        if (arena != null && arena.Dispatcher != null) arena.Dispatcher.CancelQueued("disconnected");
        if (sdk != null) { sdk.Dispose(); sdk = null; }
        pending.Clear(); pendingAuth = false; pin = "";
        actionSignature = textSignature = null;
    }
    public void Dispose()
    {
        if (local != null) { local.Requested -= Forward; local.Dispose(); local = null; }
        Disconnect(); Requested = null;
    }
    void OnGUI()
    {
        GUI.matrix = Matrix4x4.identity;
        if (!string.IsNullOrEmpty(alert) && Time.unscaledTime < alertUntil)
            GUI.Box(new Rect(Screen.width - 430, 20, 410, 70), "VIEWER ACTION\n" + alert);
        if (!panel) { GUI.Box(new Rect(10, 10, 155, 28), "F4: Hypeline"); return; }
        GUILayout.BeginArea(new Rect(10, 10, 390, 220), GUI.skin.box);
        GUILayout.Label("HYPELINE  ·  F4 closes");
        GUILayout.Label(status);
        if (sdk == null)
        {
            GUILayout.Label("Game ID"); gameId = GUILayout.TextField(gameId, 64);
            GUILayout.Label(staging ? "Environment: Staging (change in main menu)" : "Environment: Production (change in main menu)");
            GUILayout.Label("Extension PIN"); pin = GUILayout.PasswordField(pin, '*', 6);
            if (GUILayout.Button("Connect")) Connect();
        }
        else if (GUILayout.Button("Disconnect")) { Disconnect(); status = "Offline"; }
        GUILayout.EndArea();
    }
}
}
