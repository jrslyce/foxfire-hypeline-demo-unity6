using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;

namespace Foxfire
{
    // References point to normal, editable Canvas objects in the scene.
    public sealed class StartMenuView : MonoBehaviour
    {
        public CanvasGroup menuGroup;
        public Text subtitle;
        public Text actionLabel;
        public Text pauseHint;
        [TextArea] public string pausedSubtitle = "Your adventure is paused.";
        public string resumeLabel = "RESUME ADVENTURE";
        public string resumeHint = "ESC to resume";
        public string victorySubtitle = "The clearing is safe once more.";
        public string defeatSubtitle = "The forest awaits your return.";
        ArenaController arena;
        GameObject aiButton, stopButton;
        HypelineGateway hypeline;
        InputField gameIdInput, pinInput;
        Dropdown stageInput;
        Text checkStatus, connectionStatus, connectLabel;
        string initialSubtitle, initialAction, initialHint;
        bool captured;

        void CaptureDefaults()
        {
            if (captured) return;
            initialSubtitle = subtitle.text;
            initialAction = actionLabel.text;
            initialHint = pauseHint.text;
            var playButton = actionLabel.GetComponentInParent<Button>();
            if (playButton != null)
            {
                aiButton = Instantiate(playButton.gameObject, playButton.transform.parent);
                aiButton.name = "AI Mode Button";
                var rect = (RectTransform)aiButton.transform;
                rect.anchoredPosition += new Vector2(337, 0);
                if (pauseHint.transform.parent == playButton.transform.parent)
                    pauseHint.rectTransform.anchoredPosition = ((RectTransform)playButton.transform).anchoredPosition + new Vector2(0, -66);
                var button = aiButton.GetComponent<Button>();
                button.onClick = new Button.ButtonClickedEvent();
                button.onClick.AddListener(OnAiClicked);
                aiButton.GetComponentInChildren<Text>().text = "AI MODE";

                stopButton = Instantiate(playButton.gameObject, playButton.transform.parent);
                stopButton.name = "Stop Game Button";
                var stopRect = (RectTransform)stopButton.transform;
                stopRect.anchoredPosition += new Vector2(337, -66);
                stopRect.sizeDelta = new Vector2(stopRect.sizeDelta.x, 28);
                var stop = stopButton.GetComponent<Button>();
                stop.onClick = new Button.ButtonClickedEvent();
                stop.onClick.AddListener(OnStopClicked);
                stopButton.GetComponentInChildren<Text>().text = "STOP GAME";
                stopButton.SetActive(false);
                CreateHypelineControls(playButton.transform.parent);
            }
            captured = true;
        }
        public void SetState(ArenaController controller, bool visible, bool paused, Outcome outcome)
        {
            CaptureDefaults();
            arena = controller;
            hypeline = controller != null ? controller.GetComponent<HypelineGateway>() : null;
            if (hypeline != null && gameIdInput != null && !gameIdInput.isFocused)
            {
                gameIdInput.SetTextWithoutNotify(hypeline.GameId);
                stageInput.SetValueWithoutNotify(hypeline.IsStaging ? 1 : 0);
            }
            menuGroup.alpha = visible ? 1 : 0;
            menuGroup.interactable = visible;
            menuGroup.blocksRaycasts = visible;
            if (aiButton != null)
            {
                aiButton.SetActive(visible);
                aiButton.GetComponentInChildren<Text>().text = paused && controller != null && controller.Game != null && !controller.Game.PlayerControlled ? "TAKE CONTROL" : "AI MODE";
            }
            if (stopButton != null) stopButton.SetActive(visible && paused);
            if (!visible) return;
            subtitle.text = paused ? pausedSubtitle : outcome == Outcome.Victory ? victorySubtitle :
                outcome != Outcome.None ? defeatSubtitle : initialSubtitle;
            actionLabel.text = paused ? resumeLabel : initialAction;
            pauseHint.text = paused ? resumeHint : initialHint;
            pauseHint.gameObject.SetActive(paused);
        }
        public void OnPlayClicked()
        {
            if (arena != null) arena.StartOrResume();
        }
        public void OnAiClicked()
        {
            if (arena != null) arena.StartAiMode();
        }
        public void OnStopClicked()
        {
            if (arena != null) arena.StopRun();
        }
        void Update()
        {
            if (hypeline == null || gameIdInput == null) return;
            gameIdInput.interactable = !hypeline.HasSession;
            stageInput.interactable = !hypeline.HasSession;
            pinInput.interactable = !hypeline.HasSession;
            checkStatus.text = hypeline.IdCheckStatus;
            connectionStatus.text = "Channel: " + hypeline.Status;
            connectLabel.text = hypeline.HasSession ? "DISCONNECT" : "CONNECT";
        }
        static RectTransform MakeRect(string name, Transform parent, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var r = (RectTransform)go.transform;
            r.SetParent(parent, false);
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0, 1);
            r.anchoredPosition = new Vector2(x, -y);
            r.sizeDelta = new Vector2(w, h);
            return r;
        }
        static Text MakeText(string name, Transform parent, float x, float y, float w, float h, string value, int size)
        {
            var t = MakeRect(name, parent, x, y, w, h).gameObject.AddComponent<Text>();
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.text = value; t.fontSize = size; t.color = new Color(.88f, .94f, .90f);
            t.alignment = TextAnchor.MiddleLeft; t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            return t;
        }
        static Image MakeBox(string name, Transform parent, float x, float y, float w, float h)
        {
            var image = MakeRect(name, parent, x, y, w, h).gameObject.AddComponent<Image>();
            image.color = new Color(.10f, .19f, .18f, 1);
            return image;
        }
        static InputField MakeInput(string name, Transform parent, float x, float y, float w, string placeholder, bool password)
        {
            var image = MakeBox(name, parent, x, y, w, 31);
            var field = image.gameObject.AddComponent<InputField>();
            field.targetGraphic = image;
            field.textComponent = MakeText("Text", image.transform, 8, 0, w - 16, 31, "", 15);
            var hint = MakeText("Placeholder", image.transform, 8, 0, w - 16, 31, placeholder, 14);
            hint.color = new Color(.58f, .68f, .64f);
            field.placeholder = hint;
            field.characterLimit = password ? 6 : 64;
            if (password) field.contentType = InputField.ContentType.Password;
            return field;
        }
        static Button MakeButton(string name, Transform parent, float x, float y, float w, string caption, out Text label)
        {
            var image = MakeBox(name, parent, x, y, w, 31);
            image.color = new Color(.04f, .40f, .34f);
            var b = image.gameObject.AddComponent<Button>(); b.targetGraphic = image;
            label = MakeText("Label", image.transform, 0, 0, w, 31, caption, 13);
            label.alignment = TextAnchor.MiddleCenter;
            return b;
        }
        static Dropdown MakeStageDropdown(Transform parent, float x, float y, float w)
        {
            var image = MakeBox("Hypeline Environment", parent, x, y, w, 31);
            var dropdown = image.gameObject.AddComponent<Dropdown>(); dropdown.targetGraphic = image;
            dropdown.captionText = MakeText("Caption", image.transform, 8, 0, w - 20, 31, "Production", 14);
            var arrow = MakeText("Arrow", image.transform, w - 18, 0, 18, 31, "▼", 12);
            var template = MakeBox("Template", image.transform, 0, 31, w, 62);
            template.gameObject.SetActive(false);
            var scroll = template.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false; scroll.movementType = ScrollRect.MovementType.Clamped;
            var viewport = MakeBox("Viewport", template.transform, 0, 0, w, 62);
            var mask = viewport.gameObject.AddComponent<Mask>(); mask.showMaskGraphic = false;
            var content = MakeRect("Content", viewport.transform, 0, 0, w, 62);
            scroll.viewport = (RectTransform)viewport.transform; scroll.content = content;
            var item = MakeBox("Item", content, 0, 0, w, 31);
            var toggle = item.gameObject.AddComponent<Toggle>(); toggle.targetGraphic = item;
            var itemLabel = MakeText("Item Label", item.transform, 8, 0, w - 16, 31, "", 14);
            dropdown.template = (RectTransform)template.transform;
            dropdown.itemText = itemLabel;
            dropdown.options = new List<Dropdown.OptionData> { new Dropdown.OptionData("Production"), new Dropdown.OptionData("Staging") };
            return dropdown;
        }
        void CreateHypelineControls(Transform parent)
        {
            MakeText("Hypeline Heading", parent, 430, 286, 270, 22, "MUXY HYPELINE", 14);
            gameIdInput = MakeInput("Muxy Game ID", parent, 430, 311, 270, "Game ID", false);
            stageInput = MakeStageDropdown(parent, 430, 345, 130);
            pinInput = MakeInput("Hypeline PIN", parent, 568, 345, 132, "6-digit PIN", true);
            Text ignored;
            var check = MakeButton("Check Game ID", parent, 430, 379, 130, "TEST GAME ID", out ignored);
            var connect = MakeButton("Connect Hypeline", parent, 568, 379, 132, "CONNECT", out connectLabel);
            checkStatus = MakeText("Game ID status", parent, 430, 412, 270, 30, "", 12);
            connectionStatus = MakeText("Connection status", parent, 430, 444, 270, 25, "", 12);
            stageInput.onValueChanged.AddListener(value => { if (hypeline != null) hypeline.SetStage(value == 1); });
            gameIdInput.onValueChanged.AddListener(value => { if (hypeline != null) hypeline.InvalidateGameIdCheck(); });
            check.onClick.AddListener(() => { if (hypeline != null) hypeline.CheckGameId(gameIdInput.text); });
            connect.onClick.AddListener(() => {
                if (hypeline == null) return;
                if (hypeline.HasSession) hypeline.DisconnectFromMenu();
                else { hypeline.ConnectFromMenu(gameIdInput.text, pinInput.text); pinInput.text = ""; }
            });
        }
    }
}
