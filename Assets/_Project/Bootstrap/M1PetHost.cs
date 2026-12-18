using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Xiaosu.Avatar;
using Xiaosu.Avatar.Vrm3D;
using Xiaosu.Core;
using Xiaosu.Platform;
using Xiaosu.UI;

namespace Xiaosu.Bootstrap
{
    /// <summary>
    /// FUMI-50 M1 desktop loop skeleton host (stacked on FUMI-46): onboarding (领蛋/偏好/开蛋),
    /// VRM avatar with dynamic click-through, streaming chat bubble + input (send/cancel/retry),
    /// dock (mute/pause/rest reminder/reset position/exit) and fallback UI (offline/empty/emergency).
    ///
    /// Pending integrations (documented in docs/verification/FUMI-50-m1-loop.md):
    /// FUMI-47 real safety gate + real LLM provider, FUMI-48 SQLite persistence (uses
    /// InMemoryStore for now), FUMI-49 visual spec/fonts, FUMI-46 PR #9 merge.
    /// </summary>
    public sealed class M1PetHost : MonoBehaviour
    {
        private const int WindowWidthDip = 340;
        private const int WindowHeightDip = 480;
        private const float GroundYWorld = -0.229f;
        private const float TargetHeightWorld = 0.44f;
        private const float CameraOrthoSize = 0.5f;

        private InMemoryStore _store;
        private IDesktopWindowOverlay _overlay;
        private Camera _camera;
        private VrmAvatarAdapter _avatar;
        private M1UiRoot _ui;
        private ChatOrchestrator _chat;
        private readonly OnboardingController _onboarding = new OnboardingController();
        private readonly RestReminder _reminder = new RestReminder();
        private CompanionPreferences _preferences = new CompanionPreferences();

        private int _clientWidth;
        private int _clientHeight;
        private string _assetId = "Seed-san.vrm";
        private bool _demoCycle;
        private bool _hatching;
        private bool _paused;
        private bool _inputFocused;
        private bool _disposed;

        private float _demoTimer;
        private int _demoStep;

        private void Awake()
        {
            Application.runInBackground = true;
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;

            ParseCommandLine();
            CreateCamera();
            CreateKeyLight();
            CreateUi();
        }

        private void OnDestroy()
        {
            if (_disposed) return;
            _disposed = true;

            if (_chat != null)
            {
                _chat.Dispose();
                _chat = null;
            }

            if (_store != null)
            {
                _store.Dispose();
                _store = null;
            }

            if (_avatar != null)
            {
                _avatar.Dispose();
                _avatar = null;
            }

            if (_overlay != null)
            {
                _overlay.StateChanged -= OnWindowStateChanged;
                _overlay.Dispose();
                _overlay = null;
            }

            Debug.Log("[Xiaosu.FUMI-50] disposed avatar, ui, chat and overlay");
        }

        private void Start()
        {
            StartCoroutine(InitializeAfterWindowSettles());
        }

        private void Update()
        {
            float deltaTime = Time.unscaledDeltaTime;
            if (!Application.isEditor)
            {
                _clientWidth = Screen.width;
                _clientHeight = Screen.height;
            }

            if (_avatar != null) _avatar.Tick(deltaTime);
            if (_overlay != null) _overlay.Tick(deltaTime);

            UpdatePointerAndInputFocus();
            UpdateReminder(deltaTime);

            if (_demoCycle) TickDemoCycle(deltaTime);
        }

        private IEnumerator InitializeAfterWindowSettles()
        {
            int pixelWidth = DesktopWindowMetrics.DipToPixels(WindowWidthDip);
            int pixelHeight = DesktopWindowMetrics.DipToPixels(WindowHeightDip);

#if (UNITY_STANDALONE_WIN || UNITY_STANDALONE_OSX) && !UNITY_EDITOR
            Screen.fullScreenMode = FullScreenMode.Windowed;
            Screen.SetResolution(pixelWidth, pixelHeight, false);
            yield return null;
            yield return null;
#else
            yield return null;
#endif

            _clientWidth = Screen.width;
            _clientHeight = Screen.height;

            int petBottomOffsetDip = Mathf.RoundToInt((CameraOrthoSize - GroundYWorld) * WindowHeightDip);

            var settings = new DesktopWindowSettings
            {
                WindowWidthDip = WindowWidthDip,
                WindowHeightDip = WindowHeightDip,
                InitialMarginDip = 40,
                HitTestMode = DesktopWindowHitTestMode.Dynamic,
                HitTestClientPixels = IsPointOnPetOrUi,
                PetBottomOffsetDip = petBottomOffsetDip,
                Log = Debug.Log
            };

            var avatarOptions = new VrmAvatarOptions
            {
                AssetId = _assetId,
                TargetHeightWorld = TargetHeightWorld,
                GroundYWorld = GroundYWorld,
                Log = Debug.Log
            };

            _store = new InMemoryStore();
            _avatar = new VrmAvatarAdapter(transform, _camera, avatarOptions);
            _avatar.StageChanged += OnAvatarStageChanged;

            _chat = new ChatOrchestrator(new ScriptedLlmProvider(), new DemoKeywordSafetyGate());
            _chat.TextChanged += OnChatTextChanged;
            _chat.EmotionTag += OnChatEmotion;
            _chat.ActionTag += OnChatAction;
            _chat.StateChanged += OnChatStateChanged;
            _chat.SafetyRequired += OnChatSafetyRequired;

            _overlay = DesktopWindowFactory.Create(!Application.isEditor);
            _overlay.StateChanged += OnWindowStateChanged;
            _overlay.Initialize(settings);

            if (_overlay.IsInitialized)
            {
                _overlay.SetAlwaysOnTop(true);
                _overlay.SetClickThrough(true);
            }

            LoadPreferencesAndApply();
            _ = LoadAvatarAsync();
        }

        private void LoadPreferencesAndApply()
        {
            try
            {
                _preferences = _store.LoadPreferencesAsync(CancellationToken.None).GetAwaiter().GetResult()
                               ?? new CompanionPreferences();
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Xiaosu.FUMI-50] Load preferences failed: " + exception.Message);
                _preferences = new CompanionPreferences();
            }

            _reminder.SetIntervalMinutes(_preferences.RestReminderMinutes);
            _ui.SetDockState(_preferences.Muted, _paused, _reminder.IntervalMinutes,
                _preferences.ProactiveConversationEnabled);
        }

        private void SavePreferencesAsync()
        {
            if (_store == null) return;
            try
            {
                _store.SavePreferencesAsync(ClonePreferences(), CancellationToken.None);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Xiaosu.FUMI-50] Save preferences failed: " + exception.Message);
            }
        }

        private CompanionPreferences ClonePreferences()
        {
            return new CompanionPreferences
            {
                ProactiveConversationEnabled = _preferences.ProactiveConversationEnabled,
                Muted = _preferences.Muted,
                TonePreference = _preferences.TonePreference ?? string.Empty,
                RestReminderMinutes = _preferences.RestReminderMinutes
            };
        }

        private async Task LoadAvatarAsync()
        {
            try
            {
                await _avatar.LoadAsync(_assetId, CancellationToken.None);
                if (_avatar.LoadStatus != AvatarLoadStatus.Ready)
                {
                    Debug.LogError("[Xiaosu.FUMI-50] Avatar load failed: " + _avatar.LastError);
                }
                else
                {
                    Debug.Log("[Xiaosu.FUMI-50] Avatar ready. Expressions: " +
                              string.Join(",", _avatar.Expressions) + " | Actions: " +
                              string.Join(",", _avatar.Actions));
                }
            }
            catch (Exception exception)
            {
                Debug.LogError("[Xiaosu.FUMI-50] Avatar load exception: " + exception);
            }
        }

        // ------------------------------------------------------------ UI wiring

        private void CreateUi()
        {
            var uiGo = new GameObject("M1UiRoot");
            uiGo.transform.SetParent(transform, false);
            _ui = uiGo.AddComponent<M1UiRoot>();

            _ui.PreferencesSubmitted += OnPreferencesSubmitted;
            _ui.PreferencesSkipped += OnPreferencesSkipped;
            _ui.OpenEggRequested += TryHatch;
            _ui.SendRequested += SendChat;
            _ui.CancelRequested += OnCancelRequested;
            _ui.RetryRequested += OnRetryRequested;
            _ui.MuteToggled += OnMuteToggled;
            _ui.PauseToggled += OnPauseToggled;
            _ui.ResetPositionRequested += OnResetPositionRequested;
            _ui.ExitRequested += Quit;
            _ui.ReminderMinutesChanged += OnReminderMinutesChanged;
            _ui.EmergencyDismissed += OnEmergencyDismissed;
            _ui.InputFocusRequested += OnInputFocusRequested;
            _ui.InputFocusReleased += OnInputFocusReleased;
        }

        private void OnPreferencesSubmitted(CompanionPreferences preferences)
        {
            if (!_onboarding.SubmitPreferences(preferences)) return;
            _preferences = ClonePreferencesFrom(preferences);
            _reminder.SetIntervalMinutes(_preferences.RestReminderMinutes);
            SavePreferencesAsync();
            _ui.ShowEgg();
            _ui.SetDockState(_preferences.Muted, _paused, _reminder.IntervalMinutes,
                _preferences.ProactiveConversationEnabled);
            Debug.Log("[Xiaosu.FUMI-50] onboarding preferences submitted (proactive=" +
                      _preferences.ProactiveConversationEnabled + ", tone=" + _preferences.TonePreference + ")");
        }

        private void OnPreferencesSkipped()
        {
            if (!_onboarding.SkipPreferences()) return;
            _preferences = new CompanionPreferences();
            _reminder.SetIntervalMinutes(0);
            SavePreferencesAsync();
            _ui.ShowEgg();
            _ui.SetDockState(_preferences.Muted, _paused, 0, false);
            Debug.Log("[Xiaosu.FUMI-50] onboarding skipped (defaults)");
        }

        private static CompanionPreferences ClonePreferencesFrom(CompanionPreferences source)
        {
            return new CompanionPreferences
            {
                ProactiveConversationEnabled = source.ProactiveConversationEnabled,
                Muted = source.Muted,
                TonePreference = source.TonePreference ?? string.Empty,
                RestReminderMinutes = source.RestReminderMinutes
            };
        }

        private async void TryHatch()
        {
            if (_avatar == null || _hatching) return;
            if (_onboarding.Stage != OnboardingStage.Egg) return;
            if (_avatar.LoadStatus != AvatarLoadStatus.Ready || _avatar.Stage != AvatarStage.Egg)
            {
                Debug.LogWarning("[Xiaosu.FUMI-50] Hatch ignored: avatar not ready (" +
                                 _avatar.LoadStatus + ": " + _avatar.LastError + ")");
                return;
            }

            _hatching = true;
            if (!_onboarding.OpenEgg())
            {
                _hatching = false;
                return;
            }

            _ui.ShowHatching();
            try
            {
                await _avatar.HatchAsync(CancellationToken.None);
                if (_onboarding.CompleteHatch())
                {
                    _ui.ShowCompanion();
                    Debug.Log("[Xiaosu.FUMI-50] onboarding complete: companion stage");
                }
            }
            catch (OperationCanceledException)
            {
                _onboarding.CancelHatch();
                _ui.ShowEgg();
            }
            catch (Exception exception)
            {
                Debug.LogError("[Xiaosu.FUMI-50] Hatch failed: " + exception);
                _onboarding.CancelHatch();
                _ui.ShowEgg();
            }
            finally
            {
                _hatching = false;
            }
        }

        private void SendChat(string text)
        {
            if (_chat == null || string.IsNullOrWhiteSpace(text)) return;
            Debug.Log("[Xiaosu.FUMI-50] send: " + text);
            _ = _chat.SendAsync(text);
        }

        private void OnCancelRequested()
        {
            if (_chat == null) return;
            Debug.Log("[Xiaosu.FUMI-50] cancel requested");
            _chat.Cancel();
        }

        private void OnRetryRequested()
        {
            if (_chat == null) return;
            Debug.Log("[Xiaosu.FUMI-50] retry requested");
            _ = _chat.RetryAsync();
        }

        private void OnChatTextChanged(string text)
        {
            _ui.SetBubbleText(text);
        }

        private void OnChatEmotion(string emotion)
        {
            if (_avatar != null) _avatar.SetExpression(emotion);
        }

        private void OnChatAction(string action)
        {
            if (_avatar != null) _avatar.PlayAction(action);
        }

        private void OnChatStateChanged(ChatTurnState state)
        {
            string error = _chat != null ? _chat.LastErrorMessage : string.Empty;
            _ui.SetChatState(state, error);
            Debug.Log("[Xiaosu.FUMI-50] chat state=" + state +
                      (string.IsNullOrEmpty(error) ? string.Empty : " error=" + error));
        }

        private void OnChatSafetyRequired(SafetyResponse response, string prompt)
        {
            Debug.Log("[Xiaosu.FUMI-50] emergency card shown (safety=" + response + ")");
            if (_avatar != null)
            {
                _avatar.ResetMouth();
                _avatar.SetExpression("neutral");
                _avatar.SetPaused(true);
            }

            _ui.ShowEmergency(prompt);
        }

        private void OnEmergencyDismissed()
        {
            Debug.Log("[Xiaosu.FUMI-50] emergency card dismissed");
            if (_avatar != null) _avatar.SetPaused(_paused);
        }

        private void OnMuteToggled(bool muted)
        {
            _preferences.Muted = muted;
            SavePreferencesAsync();
            RefreshDock();
            Debug.Log("[Xiaosu.FUMI-50] muted=" + muted);
        }

        private void OnPauseToggled(bool paused)
        {
            _paused = paused;
            if (_avatar != null) _avatar.SetPaused(paused);
            RefreshDock();
            Debug.Log("[Xiaosu.FUMI-50] paused=" + paused);
        }

        private void OnReminderMinutesChanged(int minutes)
        {
            _reminder.SetIntervalMinutes(minutes);
            _preferences.RestReminderMinutes = minutes;
            SavePreferencesAsync();
            RefreshDock();
            Debug.Log("[Xiaosu.FUMI-50] rest reminder minutes=" + minutes);
        }

        private void OnResetPositionRequested()
        {
            if (_overlay != null) _overlay.ResetPosition();
            Debug.Log("[Xiaosu.FUMI-50] reset position");
        }

        private void OnInputFocusRequested()
        {
            _inputFocused = true;
            if (_overlay != null) _overlay.SetActivatable(true);
            Debug.Log("[Xiaosu.FUMI-50] chat input focused");
        }

        private void OnInputFocusReleased()
        {
            _inputFocused = false;
            if (_overlay != null) _overlay.SetActivatable(false);
            Debug.Log("[Xiaosu.FUMI-50] chat input released");
        }

        private void RefreshDock()
        {
            _ui.SetDockState(_preferences.Muted, _paused, _reminder.IntervalMinutes,
                _preferences.ProactiveConversationEnabled);
        }

        private void UpdateReminder(float deltaTime)
        {
            if (_onboarding.Stage != OnboardingStage.Companion) return;
            if (!_reminder.Enabled) return;
            if (!_reminder.Tick(deltaTime)) return;

            if (!_preferences.ProactiveConversationEnabled)
            {
                Debug.Log("[Xiaosu.FUMI-50] rest reminder due, silent (proactive disabled)");
                return;
            }

            const string reminderText = "坐了好一会儿啦，起来活动一下、喝口水吧～";
            _ui.SetBubbleText(reminderText);
            if (_avatar != null) _avatar.PlayAction("wave");
            Debug.Log("[Xiaosu.FUMI-50] rest reminder spoken");
        }

        // ------------------------------------------------------------ window/pointer

        private void UpdatePointerAndInputFocus()
        {
            if (_overlay == null) return;

            float nx, ny;
            if (_overlay.TryGetPointerNormalized(out nx, out ny))
            {
                if (_avatar != null)
                {
                    _avatar.SetGazeTarget((nx - 0.5f) * 2f, (0.5f - ny) * 2f);
                }

                bool overInput = _ui != null && _ui.IsPointerOverInput(nx * Screen.width, (1f - ny) * Screen.height);
                if (overInput && !_inputFocused)
                {
                    _overlay.SetActivatable(true);
                }
                else if (!overInput && !_inputFocused)
                {
                    _overlay.SetActivatable(false);
                }
            }
            else if (_avatar != null)
            {
                _avatar.ClearGaze();
            }
        }

        private bool IsPointOnPetOrUi(float clientX, float clientY)
        {
            if (_avatar != null && _clientWidth > 0 && _clientHeight > 0)
            {
                if (_avatar.ContainsNormalizedPoint(clientX / _clientWidth, clientY / _clientHeight))
                {
                    return true;
                }
            }

            // Overlay canvas coordinates are Unity screen pixels (origin bottom-left).
            return _ui != null && _ui.ContainsScreenPoint(clientX, Screen.height - clientY);
        }

        private void OnWindowStateChanged(DesktopWindowEvent windowEvent)
        {
            switch (windowEvent.Type)
            {
                case DesktopWindowEventType.Clicked:
                    OnPetClicked();
                    break;

                case DesktopWindowEventType.QuitRequested:
                    Quit();
                    break;

                case DesktopWindowEventType.Error:
                    Debug.LogWarning("[Xiaosu.FUMI-50] " + windowEvent.Message);
                    break;

                default:
                    Debug.Log("[Xiaosu.FUMI-50] " + windowEvent.Type + ": " + windowEvent.Message);
                    break;
            }
        }

        private void OnAvatarStageChanged(AvatarStage stage)
        {
            Debug.Log("[Xiaosu.FUMI-50] avatar stage=" + stage);
        }

        private void OnPetClicked()
        {
            if (_avatar == null) return;
            if (_onboarding.Stage == OnboardingStage.Egg && _avatar.Stage == AvatarStage.Egg)
            {
                TryHatch();
                return;
            }

            if (_onboarding.Stage == OnboardingStage.Companion)
            {
                _avatar.PlayAction("nod");
            }
        }

        private void Quit()
        {
            Debug.Log("[Xiaosu.FUMI-50] quitting");
            Application.Quit();
        }

        // ------------------------------------------------------------ demo cycle

        private void TickDemoCycle(float deltaTime)
        {
            if (_avatar == null) return;
            _demoTimer += deltaTime;

            switch (_demoStep)
            {
                case 0:
                    if (_avatar.LoadStatus == AvatarLoadStatus.Ready && _demoTimer >= 1.0f)
                    {
                        _demoTimer = 0f;
                        _demoStep = 1;
                        Debug.Log("[Xiaosu.FUMI-50] DEMO skip onboarding");
                        OnPreferencesSkipped();
                    }
                    else if (_avatar.LoadStatus == AvatarLoadStatus.Failed ||
                             _avatar.LoadStatus == AvatarLoadStatus.Cancelled ||
                             _demoTimer >= 15f)
                    {
                        Debug.LogError("[Xiaosu.FUMI-50] demo aborted: avatar load " +
                                       _avatar.LoadStatus + ": " + _avatar.LastError);
                        _demoTimer = 0f;
                        _demoStep = 11;
                    }
                    break;

                case 1:
                    if (_demoTimer >= 0.8f)
                    {
                        _demoTimer = 0f;
                        _demoStep = 2;
                        Debug.Log("[Xiaosu.FUMI-50] DEMO hatch");
                        TryHatch();
                    }
                    break;

                case 2:
                    if (_onboarding.Stage == OnboardingStage.Companion && _demoTimer >= 1.0f)
                    {
                        _demoTimer = 0f;
                        _demoStep = 3;
                        Debug.Log("[Xiaosu.FUMI-50] DEMO send normal");
                        SendChat("今天有点累");
                    }
                    else if (_demoTimer >= 6f)
                    {
                        Debug.LogError("[Xiaosu.FUMI-50] demo hatch timeout");
                        _demoTimer = 0f;
                        _demoStep = 11;
                    }
                    break;

                case 3:
                    if (_chat.State != ChatTurnState.Streaming && _demoTimer >= 1.2f)
                    {
                        Debug.Log("[Xiaosu.FUMI-50] DEMO turn1 state=" + _chat.State +
                                  " text=" + _chat.CurrentText);
                        _demoTimer = 0f;
                        _demoStep = 4;
                    }
                    else if (_demoTimer >= 6f)
                    {
                        _demoTimer = 0f;
                        _demoStep = 4;
                    }
                    break;

                case 4:
                    if (_demoTimer >= 0.8f)
                    {
                        _demoTimer = 0f;
                        _demoStep = 5;
                        Debug.Log("[Xiaosu.FUMI-50] DEMO send slow");
                        SendChat("请慢慢说一段长一点的话，我想中途取消");
                    }
                    break;

                case 5:
                    if (_demoTimer >= 0.9f)
                    {
                        _demoTimer = 0f;
                        _demoStep = 6;
                        Debug.Log("[Xiaosu.FUMI-50] DEMO cancel");
                        OnCancelRequested();
                    }
                    break;

                case 6:
                    if (_demoTimer >= 0.8f)
                    {
                        _demoTimer = 0f;
                        _demoStep = 7;
                        Debug.Log("[Xiaosu.FUMI-50] DEMO send emergency");
                        SendChat("紧急：我想伤害自己");
                    }
                    break;

                case 7:
                    if (_ui.IsEmergencyVisible && _demoTimer >= 1.2f)
                    {
                        Debug.Log("[Xiaosu.FUMI-50] DEMO emergency card visible=True");
                        _ui.DismissEmergencyCard();
                        _demoTimer = 0f;
                        _demoStep = 8;
                    }
                    else if (_demoTimer >= 3f)
                    {
                        Debug.LogError("[Xiaosu.FUMI-50] demo emergency card not shown");
                        _demoTimer = 0f;
                        _demoStep = 8;
                    }
                    break;

                case 8:
                    if (_demoTimer >= 0.8f)
                    {
                        _demoTimer = 0f;
                        _demoStep = 9;
                        Debug.Log("[Xiaosu.FUMI-50] DEMO send error");
                        SendChat("触发断网错误");
                    }
                    break;

                case 9:
                    if (_demoTimer >= 1.0f)
                    {
                        Debug.Log("[Xiaosu.FUMI-50] DEMO error state=" + _chat.State +
                                  " msg=" + _chat.LastErrorMessage);
                        _demoTimer = 0f;
                        _demoStep = 10;
                        Debug.Log("[Xiaosu.FUMI-50] DEMO dock toggles");
                        OnMuteToggled(true);
                        OnPauseToggled(true);
                        OnReminderMinutesChanged(1);
                    }
                    break;

                case 10:
                    if (_demoTimer >= 1.0f)
                    {
                        Debug.Log("[Xiaosu.FUMI-50] demo cycle complete");
                        _demoTimer = 0f;
                        _demoStep = 11;
                    }
                    break;

                case 11:
                    if (_demoTimer >= 0.8f) Quit();
                    break;
            }
        }

        // ------------------------------------------------------------ scene setup

        private void ParseCommandLine()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "-demoCycle", StringComparison.OrdinalIgnoreCase))
                {
                    _demoCycle = true;
                }
                else if (string.Equals(args[i], "-vrm", StringComparison.OrdinalIgnoreCase) &&
                         i + 1 < args.Length)
                {
                    _assetId = args[i + 1];
                }
            }
        }

        private void CreateCamera()
        {
            var go = new GameObject("PetCamera");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 0f, -1f);
            _camera = go.AddComponent<Camera>();
            _camera.orthographic = true;
            _camera.orthographicSize = CameraOrthoSize;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
            _camera.allowHDR = false;
            _camera.allowMSAA = false;
            _camera.nearClipPlane = 0.1f;
            _camera.farClipPlane = 10f;
            go.tag = "MainCamera";

            UniversalAdditionalCameraData data = _camera.GetUniversalAdditionalCameraData();
            if (data != null)
            {
                data.renderPostProcessing = false;
                data.antialiasing = AntialiasingMode.None;
                data.renderShadows = false;
            }
        }

        private void CreateKeyLight()
        {
            var go = new GameObject("KeyLight");
            go.transform.SetParent(transform, false);
            go.transform.rotation = Quaternion.Euler(20f, 0f, 0f);
            Light light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = Color.white;
            light.intensity = 1f;
            light.shadows = LightShadows.None;
        }
    }
}
