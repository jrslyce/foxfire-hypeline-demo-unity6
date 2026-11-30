using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using MuxyHypeline;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace Foxfire
{
    public sealed class HypelineAllStateView : MonoBehaviour
    {
        [SerializeField] Button openButton, backButton, refreshButton, copyButton;
        [SerializeField] GameObject connectionCard, stateCard;
        [SerializeField] Text status, textTemplate;
        [SerializeField] ScrollRect scroll;

        MuxyHypelineMenu menu;
        [NonSerialized] string authorization;
        [NonSerialized] string rawJson;
        Stage sessionStage;
        UnityWebRequest request;

        void Awake()
        {
            menu = GetComponent<MuxyHypelineMenu>();
            openButton.onClick.AddListener(Open);
            backButton.onClick.AddListener(Close);
            refreshButton.onClick.AddListener(Fetch);
            copyButton.onClick.AddListener(Copy);
            menu.OnPanelClosed.AddListener(Close);
        }

        internal void SetSession(Stage stage, string extensionId, string jwt)
        {
            ClearSession();
            if (string.IsNullOrEmpty(jwt) || string.IsNullOrEmpty(extensionId) || extensionId == "Unavailable") return;
            sessionStage = stage;
            authorization = extensionId + " " + jwt;
            openButton.interactable = true;
        }

        internal void ClearSession()
        {
            authorization = null;
            openButton.interactable = false;
            Close();
        }

        void OnDisable()
        {
            ClearSession();
        }

        void Update()
        {
            if (authorization == null) return;
            var manager = menu.HypelineManager;
            if (!manager.IsAuthenticated() || sessionStage != manager.Stage)
            {
                ClearSession();
                return;
            }
            if (request == null || !request.isDone) return;
            using (var completed = request)
            {
                request = null;
                refreshButton.interactable = true;
                if (completed.result != UnityWebRequest.Result.Success)
                {
                    long code = completed.responseCode;
                    status.text = code == 401 || code == 403 ? $"Muxy denied access (HTTP {code}). Reconnect with a fresh PIN."
                        : code > 0 ? $"Muxy returned HTTP {code}. Select Refresh to try again."
                        : "Couldn’t reach Muxy. Check your connection and select Refresh.";
                    return;
                }
                ShowResponse(completed.downloadHandler.text);
            }
        }

        void Open()
        {
            if (authorization == null || !menu.HypelineManager.IsAuthenticated()) return;
            connectionCard.SetActive(false);
            stateCard.SetActive(true);
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(backButton.gameObject);
            Fetch();
        }

        void Fetch()
        {
            if (request != null || authorization == null || sessionStage != menu.HypelineManager.Stage ||
                !menu.HypelineManager.IsAuthenticated()) return;
            ClearResponse();
            string endpoint;
            switch (sessionStage)
            {
                case Stage.Production: endpoint = "https://api.muxy.io/v1/e/all_state"; break;
                case Stage.Staging: endpoint = "https://api.staging.muxy.io/v1/e/all_state"; break;
                default:
                    status.text = "All State is available on staging and production.";
                    return;
            }

            request = UnityWebRequest.Get(endpoint);
            request.redirectLimit = 0;
            request.timeout = 15;
            request.SetRequestHeader("Accept", "application/json");
            request.SetRequestHeader("Authorization", authorization);
            status.text = "Loading All State…";
            refreshButton.interactable = false;
            request.SendWebRequest();
        }

        void Close()
        {
            if (request != null)
            {
                request.Abort();
                request.Dispose();
                request = null;
            }
            if (!stateCard.activeSelf) return;
            stateCard.SetActive(false);
            connectionCard.SetActive(true);
            ClearResponse();
            if (menu != null && menu.IsPanelOpen && openButton.interactable && EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(openButton.gameObject);
        }

        void ClearResponse()
        {
            rawJson = null;
            copyButton.interactable = false;
            refreshButton.interactable = true;
            status.text = string.Empty;
            // Keep the inactive template. A disabled block leaves the layout immediately,
            // even when Unity defers its destruction until the end of the frame.
            foreach (Transform child in scroll.content)
            {
                if (child == textTemplate.transform) continue;
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }
            scroll.StopMovement();
            scroll.verticalNormalizedPosition = 1f;
        }

        void ShowResponse(string body)
        {
            if (string.IsNullOrWhiteSpace(body) || !body.TrimStart().StartsWith("{", StringComparison.Ordinal))
            {
                status.text = "Muxy returned an empty or unexpected response. Select Refresh to try again.";
                return;
            }

            string display;
            try
            {
                using (var reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(body), XmlDictionaryReaderQuotas.Max))
                using (var stream = new MemoryStream())
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, Encoding.UTF8, false, true, "  "))
                {
                    writer.WriteNode(reader, false);
                    writer.Flush();
                    display = Encoding.UTF8.GetString(stream.ToArray());
                }
                status.text = string.Empty;
            }
            catch (XmlException)
            {
                // Some state strings cannot be represented by the XML-backed formatter.
                display = body;
                status.text = "Showing the original response.";
            }

            // One Unity UI Text mesh cannot hold an arbitrarily large JSON document.
            const int blockSize = 4096;
            for (int offset = 0; offset < display.Length;)
            {
                int length = Math.Min(blockSize, display.Length - offset);
                if (offset + length < display.Length)
                {
                    int newline = display.LastIndexOf('\n', offset + length - 1, length);
                    if (newline >= offset) length = newline - offset + 1;
                    else if (char.IsHighSurrogate(display[offset + length - 1])) length--;
                }
                var block = Instantiate(textTemplate, scroll.content, false);
                block.text = display.Substring(offset, length).TrimEnd('\r', '\n');
                block.gameObject.SetActive(true);
                offset += length;
            }
            Canvas.ForceUpdateCanvases();
            scroll.verticalNormalizedPosition = 1f;
            rawJson = body;
            copyButton.interactable = true;
        }

        void Copy()
        {
            if (rawJson == null || !menu.HypelineManager.IsAuthenticated()) return;
            GUIUtility.systemCopyBuffer = rawJson;
            status.text = "JSON copied to clipboard.";
        }
    }
}
