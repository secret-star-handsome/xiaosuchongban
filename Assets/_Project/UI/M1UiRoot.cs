using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Xiaosu.Core;

namespace Xiaosu.UI
{
    /// <summary>
    /// Programmatic UGUI for the M1 desktop loop (FUMI-50): onboarding (领蛋/偏好/开蛋),
    /// streaming chat bubble + input bar (send/cancel/retry), dock (mute/pause/reminder/
    /// reset/exit) and the emergency help card. Visual values are placeholders until
    /// FUMI-49's visual spec arrives. No prefabs or font assets are required: a dynamic
    /// OS CJK font is created at runtime.
    /// </summary>
    public sealed class M1UiRoot : MonoBehaviour
    {
        private static readonly Color CardBg = new Color(1f, 0.985f, 0.96f, 0.96f);
        private static readonly Color Ink = new Color(0.20f, 0.17f, 0.16f, 1f);
        private static readonly Color MutedInk = new Color(0.47f, 0.43f, 0.40f, 1f);
        private static readonly Color Accent = new Color(0.96f, 0.56f, 0.24f, 1f);
        private static readonly Color ButtonBg = new Color(1f, 0.92f, 0.84f, 0.97f);
        private static readonly Color ButtonText = new Color(0.35f, 0.22f, 0.12f, 1f);
        private static readonly Color Danger = new Color(0.78f, 0.16f, 0.16f, 1f);

        private const float RefWidth = 340f;
        private const float RefHeight = 480f;

        private Font _font;
        private RectTransform _root;
        private RectTransform _onboardingPanel;
        private RectTransform _welcomeCard;
        private RectTransform _eggPanel;
        private Button _proactiveButton;
        private Text _proactiveLabel;
        private InputField _toneInput;
        private bool _proactiveSelected;
        private Button _eggButton;
        private Text _eggButtonLabel;
        private RectTransform _chatPanel;
        private Text _bubbleText;
        private Text _statusText;
        private RectTransform _bottomPanel;
        private RectTransform _inputRect;
        private InputField _chatInput;
        private Button _sendButton;
        private Button _cancelButton;
        private Button _retryButton;
        private Button _muteButton;
        private Button _pauseButton;
        private Button _reminderButton;
        private Button _resetButton;
        private Button _exitButton;
        private Text _muteLabel;
        private Text _pauseLabel;
        private Text _reminderLabel;
        private RectTransform _emergencyPanel;
        private Text _emergencyText;

        private readonly List<RectTransform> _interactiveRects = new List<RectTransform>();
        private bool _inputFocusedLast;
        private bool _built;

        public event Action<CompanionPreferences> PreferencesSubmitted;
        public event Action PreferencesSkipped;
        public event Action OpenEggRequested;
        public event Action<string> SendRequested;
        public event Action CancelRequested;
        public event Action RetryRequested;
        public event Action<bool> MuteToggled;
        public event Action<bool> PauseToggled;
        public event Action ResetPositionRequested;
        public event Action ExitRequested;
        public event Action<int> ReminderMinutesChanged;
        public event Action EmergencyDismissed;
        public event Action InputFocusRequested;
        public event Action InputFocusReleased;

        private void Awake()
        {
            Build();
        }

        private void Update()
        {
            if (!_built || _chatInput == null) return;
            bool focused = EventSystem.current != null &&
                           EventSystem.current.currentSelectedGameObject == _chatInput.gameObject;
            if (focused == _inputFocusedLast) return;
            _inputFocusedLast = focused;
            if (focused)
            {
                Action handler = InputFocusRequested;
                if (handler != null) handler();
            }
            else
            {
                Action handler = InputFocusReleased;
                if (handler != null) handler();
            }
        }

        public void Build()
        {
            if (_built) return;
            _built = true;

            _font = Font.CreateDynamicFontFromOSFont(
                new[] { "Microsoft YaHei", "PingFang SC", "Heiti SC", "Noto Sans CJK SC", "SimHei", "Arial" }, 18);
            if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            if (EventSystem.current == null)
            {
                var eventSystem = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
                eventSystem.transform.SetParent(transform, false);
            }

            var canvasGo = new GameObject("M1Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(RefWidth, RefHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            _root = (RectTransform)canvasGo.transform;

            BuildOnboarding();
            BuildChat();
            BuildDockAndInput();
            BuildEmergency();

            ShowWelcome();
        }

        // ------------------------------------------------------------ public API

        public void ShowWelcome()
        {
            if (!_built) return;
            _onboardingPanel.gameObject.SetActive(true);
            _welcomeCard.gameObject.SetActive(true);
            _eggPanel.gameObject.SetActive(false);
            _chatPanel.gameObject.SetActive(false);
            _bottomPanel.gameObject.SetActive(false);
            _emergencyPanel.gameObject.SetActive(false);
            _proactiveSelected = false;
            RefreshProactiveLabel();
            if (_toneInput != null) _toneInput.text = string.Empty;
        }

        public void ShowEgg()
        {
            if (!_built) return;
            _onboardingPanel.gameObject.SetActive(true);
            _welcomeCard.gameObject.SetActive(false);
            _eggPanel.gameObject.SetActive(true);
            _chatPanel.gameObject.SetActive(false);
            _bottomPanel.gameObject.SetActive(false);
            _eggButton.interactable = true;
            _eggButtonLabel.text = "点击开蛋";
        }

        public void ShowHatching()
        {
            if (!_built) return;
            _onboardingPanel.gameObject.SetActive(true);
            _welcomeCard.gameObject.SetActive(false);
            _eggPanel.gameObject.SetActive(true);
            _eggButton.interactable = false;
            _eggButtonLabel.text = "破壳中…";
        }

        public void ShowCompanion()
        {
            if (!_built) return;
            _onboardingPanel.gameObject.SetActive(false);
            _chatPanel.gameObject.SetActive(true);
            _bottomPanel.gameObject.SetActive(true);
            _bubbleText.text = string.Empty;
            _statusText.text = string.Empty;
            SetChatState(ChatTurnState.Idle, string.Empty);
        }

        public void SetBubbleText(string text)
        {
            if (_bubbleText != null) _bubbleText.text = text ?? string.Empty;
        }

        public void SetChatState(ChatTurnState state, string errorMessage)
        {
            if (!_built) return;
            bool streaming = state == ChatTurnState.Streaming;
            _sendButton.interactable = !streaming;
            _cancelButton.interactable = streaming;
            _retryButton.interactable = state == ChatTurnState.Cancelled || state == ChatTurnState.Failed;

            switch (state)
            {
                case ChatTurnState.Streaming:
                    _statusText.text = "正在回复…";
                    _statusText.color = MutedInk;
                    break;
                case ChatTurnState.Cancelled:
                    _statusText.text = "已取消";
                    _statusText.color = MutedInk;
                    break;
                case ChatTurnState.Failed:
                    _statusText.text = errorMessage ?? string.Empty;
                    _statusText.color = Danger;
                    break;
                default:
                    _statusText.text = string.Empty;
                    break;
            }
        }

        public void SetDockState(bool muted, bool paused, int reminderMinutes, bool proactiveEnabled)
        {
            if (!_built) return;
            _muteLabel.text = muted ? "取消静音" : "静音";
            _pauseLabel.text = paused ? "继续互动" : "暂停互动";
            if (reminderMinutes <= 0) _reminderLabel.text = "提醒:关";
            else _reminderLabel.text = "提醒:" + reminderMinutes + "分";
        }

        public void SetReminderMinutes(int reminderMinutes)
        {
            if (!_built) return;
            if (reminderMinutes <= 0) _reminderLabel.text = "提醒:关";
            else _reminderLabel.text = "提醒:" + reminderMinutes + "分";
        }

        public void ShowEmergency(string prompt)
        {
            if (!_built) return;
            _emergencyText.text = prompt ?? string.Empty;
            _emergencyPanel.gameObject.SetActive(true);
            _emergencyPanel.SetAsLastSibling();
        }

        public void DismissEmergencyCard()
        {
            if (!_built || !_emergencyPanel.gameObject.activeSelf) return;
            DismissEmergency();
        }

        public bool IsEmergencyVisible
        {
            get { return _built && _emergencyPanel.gameObject.activeSelf; }
        }

        public bool ContainsScreenPoint(float screenX, float screenY)
        {
            if (!_built) return false;
            var point = new Vector2(screenX, screenY);
            for (int i = 0; i < _interactiveRects.Count; i++)
            {
                RectTransform rect = _interactiveRects[i];
                if (rect == null || !rect.gameObject.activeInHierarchy) continue;
                if (RectTransformUtility.RectangleContainsScreenPoint(rect, point, null)) return true;
            }
            return false;
        }

        public bool IsPointerOverInput(float screenX, float screenY)
        {
            if (!_built || _inputRect == null || !_inputRect.gameObject.activeInHierarchy) return false;
            return RectTransformUtility.RectangleContainsScreenPoint(_inputRect, new Vector2(screenX, screenY), null);
        }

        public void FocusInput()
        {
            if (EventSystem.current != null && _chatInput != null)
            {
                EventSystem.current.SetSelectedGameObject(_chatInput.gameObject);
            }
        }

        public string InputText
        {
            get { return _chatInput != null ? _chatInput.text : string.Empty; }
            set { if (_chatInput != null) _chatInput.text = value ?? string.Empty; }
        }

        // ------------------------------------------------------------ building

        private void BuildOnboarding()
        {
            _onboardingPanel = NewRect("OnboardingPanel", _root);
            Stretch(_onboardingPanel, 0f, 0f, 0f, 0f);
            _interactiveRects.Add(_onboardingPanel);

            _welcomeCard = NewRect("WelcomeCard", _onboardingPanel);
            _welcomeCard.anchorMin = new Vector2(0.5f, 0.5f);
            _welcomeCard.anchorMax = new Vector2(0.5f, 0.5f);
            _welcomeCard.pivot = new Vector2(0.5f, 0.5f);
            _welcomeCard.anchoredPosition = new Vector2(0f, 24f);
            _welcomeCard.sizeDelta = new Vector2(296f, 232f);
            var cardImage = _welcomeCard.gameObject.AddComponent<Image>();
            cardImage.color = CardBg;
            cardImage.raycastTarget = true;

            Text title = NewText(_welcomeCard, "Title", "领一颗晓苏蛋", 20, Ink, TextAnchor.MiddleCenter);
            title.fontStyle = FontStyle.Bold;
            AnchorTop(title.rectTransform, 12f, 12f, 12f, 30f);

            Text subtitle = NewText(_welcomeCard, "Subtitle", "选填相处偏好，也可以直接跳过", 12, MutedInk, TextAnchor.MiddleCenter);
            AnchorTop(subtitle.rectTransform, 12f, 12f, 44f, 18f);

            _proactiveButton = NewButtonAt(_welcomeCard, "ProactiveButton", "主动互动：关（默认）",
                ToggleProactive, out _proactiveLabel, 13);
            PlaceTopLeft(_proactiveButton.GetComponent<RectTransform>(), 18f, 70f, 260f, 30f);

            Text toneLabel = NewText(_welcomeCard, "ToneLabel", "语气偏好（可选，如：温柔一点）", 11, MutedInk, TextAnchor.MiddleLeft);
            PlaceTopLeft(toneLabel.rectTransform, 18f, 108f, 260f, 16f);

            _toneInput = NewInputField(_welcomeCard, "ToneInput", "比如：简短、温柔", 13);
            PlaceTopLeft(_toneInput.GetComponent<RectTransform>(), 18f, 126f, 260f, 28f);

            Button save = NewButtonAt(_welcomeCard, "SaveButton", "保存并领蛋", SubmitPreferences, out _, 12);
            PlaceTopLeft(save.GetComponent<RectTransform>(), 18f, 180f, 126f, 32f);

            Button skip = NewButtonAt(_welcomeCard, "SkipButton", "跳过，直接领蛋", SkipPreferences, out _, 12);
            PlaceTopLeft(skip.GetComponent<RectTransform>(), 152f, 180f, 126f, 32f);

            _eggPanel = NewRect("EggPanel", _onboardingPanel);
            Stretch(_eggPanel, 0f, 0f, 0f, 0f);

            _eggButton = NewButtonAt(_eggPanel, "EggButton", "点击开蛋", RequestOpenEgg, out _eggButtonLabel, 18);
            RectTransform eggRect = _eggButton.GetComponent<RectTransform>();
            eggRect.anchorMin = new Vector2(0.5f, 0.5f);
            eggRect.anchorMax = new Vector2(0.5f, 0.5f);
            eggRect.pivot = new Vector2(0.5f, 0.5f);
            eggRect.anchoredPosition = new Vector2(0f, 30f);
            eggRect.sizeDelta = new Vector2(190f, 52f);

            Text eggHint = NewText(_eggPanel, "EggHint", "点击蛋或按钮，揭晓你的晓苏", 12, MutedInk, TextAnchor.MiddleCenter);
            eggHint.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            eggHint.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            eggHint.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            eggHint.rectTransform.anchoredPosition = new Vector2(0f, -12f);
            eggHint.rectTransform.sizeDelta = new Vector2(260f, 20f);
        }

        private void BuildChat()
        {
            _chatPanel = NewRect("ChatPanel", _root);
            Stretch(_chatPanel, 0f, 0f, 0f, 0f);

            RectTransform bubble = NewRect("Bubble", _chatPanel);
            AnchorTop(bubble, 12f, 12f, 10f, 104f);
            var bubbleImage = bubble.gameObject.AddComponent<Image>();
            bubbleImage.color = CardBg;
            bubbleImage.raycastTarget = false;

            _bubbleText = NewText(bubble, "BubbleText", string.Empty, 14, Ink, TextAnchor.UpperLeft);
            Stretch(_bubbleText.rectTransform, 10f, 10f, 8f, 8f);

            _statusText = NewText(_chatPanel, "StatusText", string.Empty, 12, MutedInk, TextAnchor.MiddleLeft);
            AnchorTop(_statusText.rectTransform, 16f, 16f, 118f, 18f);
        }

        private void BuildDockAndInput()
        {
            _bottomPanel = NewRect("BottomPanel", _root);
            Stretch(_bottomPanel, 0f, 0f, 0f, 0f);

            _chatInput = NewInputField(_bottomPanel, "ChatInput", "和晓苏说点什么…", 13);
            _inputRect = _chatInput.GetComponent<RectTransform>();
            PlaceBottomLeft(_inputRect, 8f, 48f, 174f, 36f);
            _chatInput.onEndEdit.AddListener(OnChatInputEndEdit);

            _sendButton = NewButtonAt(_bottomPanel, "SendButton", "发送", OnSendClicked, out _, 12);
            PlaceBottomLeft(_sendButton.GetComponent<RectTransform>(), 186f, 48f, 46f, 36f);

            _cancelButton = NewButtonAt(_bottomPanel, "CancelButton", "取消", OnCancelClicked, out _, 12);
            PlaceBottomLeft(_cancelButton.GetComponent<RectTransform>(), 236f, 48f, 46f, 36f);

            _retryButton = NewButtonAt(_bottomPanel, "RetryButton", "重试", OnRetryClicked, out _, 12);
            PlaceBottomLeft(_retryButton.GetComponent<RectTransform>(), 286f, 48f, 46f, 36f);

            const float dockY = 8f;
            const float dockH = 32f;
            const float gap = 4f;
            float w = (RefWidth - 16f - gap * 4f) / 5f;
            float x = 8f;

            _muteButton = NewButtonAt(_bottomPanel, "MuteButton", "静音", OnMuteClicked, out _muteLabel, 11);
            PlaceBottomLeft(_muteButton.GetComponent<RectTransform>(), x, dockY, w, dockH);
            x += w + gap;

            _pauseButton = NewButtonAt(_bottomPanel, "PauseButton", "暂停互动", OnPauseClicked, out _pauseLabel, 11);
            PlaceBottomLeft(_pauseButton.GetComponent<RectTransform>(), x, dockY, w, dockH);
            x += w + gap;

            _reminderButton = NewButtonAt(_bottomPanel, "ReminderButton", "提醒:关", OnReminderClicked, out _reminderLabel, 11);
            PlaceBottomLeft(_reminderButton.GetComponent<RectTransform>(), x, dockY, w, dockH);
            x += w + gap;

            _resetButton = NewButtonAt(_bottomPanel, "ResetButton", "复位", OnResetClicked, out _, 11);
            PlaceBottomLeft(_resetButton.GetComponent<RectTransform>(), x, dockY, w, dockH);
            x += w + gap;

            _exitButton = NewButtonAt(_bottomPanel, "ExitButton", "退出", OnExitClicked, out _, 11);
            PlaceBottomLeft(_exitButton.GetComponent<RectTransform>(), x, dockY, w, dockH);
        }

        private void BuildEmergency()
        {
            _emergencyPanel = NewRect("EmergencyPanel", _root);
            Stretch(_emergencyPanel, 0f, 0f, 0f, 0f);
            var dim = _emergencyPanel.gameObject.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.55f);
            dim.raycastTarget = true;
            _interactiveRects.Add(_emergencyPanel);

            RectTransform card = NewRect("EmergencyCard", _emergencyPanel);
            card.anchorMin = new Vector2(0.5f, 0.5f);
            card.anchorMax = new Vector2(0.5f, 0.5f);
            card.pivot = new Vector2(0.5f, 0.5f);
            card.anchoredPosition = new Vector2(0f, 10f);
            card.sizeDelta = new Vector2(304f, 248f);
            var cardImage = card.gameObject.AddComponent<Image>();
            cardImage.color = new Color(1f, 0.97f, 0.96f, 1f);
            cardImage.raycastTarget = true;

            Text title = NewText(card, "EmergencyTitle", "紧急求助", 20, Danger, TextAnchor.MiddleCenter);
            title.fontStyle = FontStyle.Bold;
            AnchorTop(title.rectTransform, 12f, 12f, 14f, 30f);

            _emergencyText = NewText(card, "EmergencyText", string.Empty, 14, Ink, TextAnchor.UpperLeft);
            Stretch(_emergencyText.rectTransform, 16f, 16f, 52f, 54f);

            Button dismiss = NewButtonAt(card, "DismissButton", "我已知晓", DismissEmergency, out _, 13);
            PlaceBottomCenter(dismiss.GetComponent<RectTransform>(), 12f, 124f, 34f);

            _emergencyPanel.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------ handlers

        private void ToggleProactive()
        {
            _proactiveSelected = !_proactiveSelected;
            RefreshProactiveLabel();
        }

        private void RefreshProactiveLabel()
        {
            if (_proactiveLabel != null)
            {
                _proactiveLabel.text = _proactiveSelected ? "主动互动：开" : "主动互动：关（默认）";
            }
        }

        private void SubmitPreferences()
        {
            var preferences = new CompanionPreferences
            {
                ProactiveConversationEnabled = _proactiveSelected,
                Muted = false,
                TonePreference = _toneInput != null ? (_toneInput.text ?? string.Empty).Trim() : string.Empty,
                RestReminderMinutes = 0
            };
            Action<CompanionPreferences> handler = PreferencesSubmitted;
            if (handler != null) handler(preferences);
        }

        private void SkipPreferences()
        {
            Action handler = PreferencesSkipped;
            if (handler != null) handler();
        }

        private void RequestOpenEgg()
        {
            Action handler = OpenEggRequested;
            if (handler != null) handler();
        }

        private void OnSendClicked()
        {
            string text = _chatInput != null ? (_chatInput.text ?? string.Empty).Trim() : string.Empty;
            if (text.Length == 0) return;
            _chatInput.text = string.Empty;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            Action<string> handler = SendRequested;
            if (handler != null) handler(text);
        }

        private void OnChatInputEndEdit(string value)
        {
            // Enter submits the message (legacy InputField fires onEndEdit on submit).
            if (!string.IsNullOrEmpty(value) && Input.GetKeyDown(KeyCode.Return))
            {
                OnSendClicked();
            }
        }

        private void OnCancelClicked()
        {
            Action handler = CancelRequested;
            if (handler != null) handler();
        }

        private void OnRetryClicked()
        {
            Action handler = RetryRequested;
            if (handler != null) handler();
        }

        private void OnMuteClicked()
        {
            Action<bool> handler = MuteToggled;
            if (handler != null) handler(_muteLabel != null && _muteLabel.text == "静音");
        }

        private void OnPauseClicked()
        {
            Action<bool> handler = PauseToggled;
            if (handler != null) handler(_pauseLabel != null && _pauseLabel.text == "暂停互动");
        }

        private void OnReminderClicked()
        {
            int next = 0;
            if (_reminderLabel != null)
            {
                if (_reminderLabel.text == "提醒:关") next = 1;
                else if (_reminderLabel.text == "提醒:1分") next = 5;
                else next = 0;
            }

            SetReminderMinutes(next);
            Action<int> handler = ReminderMinutesChanged;
            if (handler != null) handler(next);
        }

        private void OnResetClicked()
        {
            Action handler = ResetPositionRequested;
            if (handler != null) handler();
        }

        private void OnExitClicked()
        {
            Action handler = ExitRequested;
            if (handler != null) handler();
        }

        private void DismissEmergency()
        {
            _emergencyPanel.gameObject.SetActive(false);
            Action handler = EmergencyDismissed;
            if (handler != null) handler();
        }

        // ------------------------------------------------------------ UGUI helpers

        private RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        private Text NewText(RectTransform parent, string name, string content, int fontSize, Color color, TextAnchor alignment)
        {
            RectTransform rect = NewRect(name, parent);
            var text = rect.gameObject.AddComponent<Text>();
            text.font = _font;
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = alignment;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            text.supportRichText = false;
            text.text = content;
            return text;
        }

        private Button NewButtonAt(RectTransform parent, string name, string label, Action onClick, out Text labelText, int fontSize)
        {
            RectTransform rect = NewRect(name, parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = ButtonBg;
            image.raycastTarget = true;

            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            ColorBlock colors = button.colors;
            colors.highlightedColor = new Color(1f, 0.86f, 0.72f, 1f);
            colors.pressedColor = Accent;
            colors.disabledColor = new Color(0.85f, 0.83f, 0.80f, 0.7f);
            button.colors = colors;
            if (onClick != null) button.onClick.AddListener(() => onClick());

            labelText = NewText(rect, "Label", label, fontSize, ButtonText, TextAnchor.MiddleCenter);
            Stretch(labelText.rectTransform, 2f, 2f, 2f, 2f);

            _interactiveRects.Add(rect);
            return button;
        }

        private InputField NewInputField(RectTransform parent, string name, string placeholderText, int fontSize)
        {
            RectTransform rect = NewRect(name, parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = new Color(1f, 1f, 1f, 0.97f);
            image.raycastTarget = true;

            var field = rect.gameObject.AddComponent<InputField>();

            RectTransform textRect = NewRect("Text", rect);
            Stretch(textRect, 8f, 8f, 4f, 4f);
            var text = textRect.gameObject.AddComponent<Text>();
            text.font = _font;
            text.fontSize = fontSize;
            text.color = Ink;
            text.alignment = TextAnchor.MiddleLeft;
            text.supportRichText = false;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Truncate;

            RectTransform placeholderRect = NewRect("Placeholder", rect);
            Stretch(placeholderRect, 8f, 8f, 4f, 4f);
            var placeholder = placeholderRect.gameObject.AddComponent<Text>();
            placeholder.font = _font;
            placeholder.fontSize = fontSize;
            placeholder.color = new Color(0.60f, 0.57f, 0.54f, 1f);
            placeholder.alignment = TextAnchor.MiddleLeft;
            placeholder.raycastTarget = false;
            placeholder.fontStyle = FontStyle.Italic;
            placeholder.text = placeholderText;

            field.textComponent = text;
            field.placeholder = placeholder;
            field.targetGraphic = image;
            field.lineType = InputField.LineType.SingleLine;

            _interactiveRects.Add(rect);
            return field;
        }

        private static void Stretch(RectTransform rect, float left, float right, float top, float bottom)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }

        private static void AnchorTop(RectTransform rect, float left, float right, float top, float height)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(left, -(top + height));
            rect.offsetMax = new Vector2(-right, -top);
        }

        private static void PlaceTopLeft(RectTransform rect, float x, float yFromTop, float width, float height)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -yFromTop);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static void PlaceBottomLeft(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(0f, 0f);
            rect.pivot = new Vector2(0f, 0f);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static void PlaceBottomCenter(RectTransform rect, float y, float width, float height)
        {
            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = new Vector2(0f, y);
            rect.sizeDelta = new Vector2(width, height);
        }
    }
}
