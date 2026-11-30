using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using MuxyHypeline;
using UnityEngine;

namespace Foxfire
{
// One owner for the SDK and the existing local simulator. No credentials are persisted.
public sealed class HypelineGateway : MonoBehaviour, IViewerInteractionGateway
{
    ArenaController arena;
    LocalSimulatorGateway local;
    SDK sdk;
    string gameId = "gamelink-testing", pin = "", status = "Offline";
    bool panel, pendingAuth;
    string actionSignature, textSignature, alert;
    float alertUntil;
    readonly Dictionary<string, GameActionUsed> pending = new Dictionary<string, GameActionUsed>();
    public event Action<ActionRequest> Requested;
    public string Status { get { return status; } }
    public bool Ready { get { return true; } } // Local simulation remains usable offline.
    public bool IsSimulation { get { return true; } }

    public void Initialize(ArenaController owner, LocalSimulatorGateway simulator)
    {
        arena = owner;
        local = simulator;
        local.Requested += Forward;
    }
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
        if (string.IsNullOrEmpty(id) || pin.Trim().Length != 6)
        { status = "Enter a Game ID and a six-character PIN."; return; }
        try
        {
            sdk = new SDK(id);
            sdk.RunInProduction();
            pendingAuth = true;
            status = "Authenticating...";
            sdk.AuthenticateWithPIN(pin.Trim(), response =>
            {
                pendingAuth = false;
                pin = "";
                if (response.HasError) { status = "Authentication failed. Disconnect and try a fresh PIN."; return; }
                sdk.OnGameActionUsed(used => { });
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
            action.OnGameActionUsed.AddListener(Receive);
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
            GUILayout.Label("Extension PIN"); pin = GUILayout.PasswordField(pin, '*', 6);
            if (GUILayout.Button("Connect")) Connect();
        }
        else if (GUILayout.Button("Disconnect")) { Disconnect(); status = "Offline"; }
        GUILayout.EndArea();
    }
}
}
