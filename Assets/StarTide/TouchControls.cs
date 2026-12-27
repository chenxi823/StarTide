using System;
using System.Globalization;
using UnityEngine;

namespace Tide
{
    public sealed partial class TideGame
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        internal static bool MobileUI => true;
#else
        // Exercise the same layout with a mouse in desktop player tests.
        internal static bool MobileUI { get; } = Array.IndexOf(Environment.GetCommandLineArgs(), "-mobileUI") >= 0;
#endif
        private const float MobileRailWidth = 68f;
        private const float DialogScale = 1.24f;
        private static readonly Vector2 DialogCenter = new Vector2(RefW * .5f, RefH * .5f);
        private static readonly Vector2 NoPointer = new Vector2(-4096, -4096);
        private static readonly int[] TouchButtons = { BtnPause, BtnSpeedCycle, BtnMute, BtnRestart, BtnNewSeed, BtnHide };

        private int _finger = -1;
        private int _volumeDrag = -1;
        private float _restoreHintUntil;
        private bool _pauseAfterLaunch;
        private bool _keepingAwake;
        private bool _aimGesture;
        private Vector2 _aimStart;
        private float _aimStartTime;
        private int _aimStartFrame;
        private int _lockedBeforeTouch;
        private bool _aimMoved;

        private bool PointerDown { get; set; }
        private bool PointerHeld { get; set; }
        private bool PointerUp { get; set; }
        private bool BackPressed { get; set; }
#if UNITY_ANDROID && !UNITY_EDITOR
        // Unity temporarily removes its predictive-back callback on pause.
        // If a slow surface misses the resume, Android's next default action
        // would finish the activity. Keep a normal-priority game callback
        // below Unity's handler for the lifetime of this activity.
        private sealed class AndroidBack : AndroidJavaProxy
        {
            internal int pending;
            internal AndroidBack() : base("android.window.OnBackInvokedCallback") { }

            [UnityEngine.Scripting.Preserve]
            public void onBackInvoked() => System.Threading.Interlocked.Exchange(ref pending, 1);
        }

        private AndroidBack _androidBack;
        private bool _exitRequested;

        private void SetAndroidBack(bool enabled, Action onComplete = null)
        {
            if (enabled)
            {
                using var version = new AndroidJavaClass("android.os.Build$VERSION");
                if (version.GetStatic<int>("SDK_INT") < 33) return;
                _androidBack = new AndroidBack();
            }
            var callback = _androidBack;
            if (callback == null)
            {
                onComplete?.Invoke();
                return;
            }
            if (!enabled) _androidBack = null;
            UnityEngine.Android.AndroidApplication.InvokeOnUIThread(() =>
            {
                try
                {
                    var activity = UnityEngine.Android.AndroidApplication.currentActivity;
                    if (activity == null) return;
                    using var dispatcher = activity.Call<AndroidJavaObject>("getOnBackInvokedDispatcher");
                    if (enabled) dispatcher.Call("registerOnBackInvokedCallback", 0, callback);
                    else dispatcher.Call("unregisterOnBackInvokedCallback", callback);
                }
                finally
                {
                    if (onComplete != null)
                        UnityEngine.Android.AndroidApplication.InvokeOnUnityMainThread(onComplete);
                }
            });
        }

        // When Android itself tears down the activity, its dispatcher goes
        // away with it. Do not enqueue a managed callback during player unload.
        private void OnApplicationQuit() => _exitRequested = true;
#endif

        private void RequestExit()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (_exitRequested) return;
            _exitRequested = true;
            // Let the UI thread unregister our back handler before quitting.
            // Waiting synchronously here could deadlock a simultaneous pause.
            SetAndroidBack(false, () => Application.Quit());
#else
            Application.Quit();
#endif
        }

#if UNITY_STANDALONE
        private bool _hasTestPointer;
        private (Vector2 point, bool down, bool held, bool up, bool back) _testPointer;
#endif
        private bool ScaledDialog => MobileUI && _page != Page.Title && _page != Page.Launch
                                             && _page != Page.Lab && _page != Page.Match;

        private static Vector2 CanvasPoint(Vector2 screenPoint)
        {
            ComputeViewport(out float s, out float x, out float y);
            return new Vector2(screenPoint.x - x, Screen.height - screenPoint.y - y) / Mathf.Max(s, .001f);
        }

#if UNITY_STANDALONE
        private void SetTestPointer(Vector2 point, bool down, bool held, bool up, bool back = false)
        {
            if (!_qa || !MobileUI) return;
            _testPointer = (point, down, held, up, back);
            _hasTestPointer = true;
        }
#endif

        private void ReadPointer()
        {
            BackPressed = Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1);
#if UNITY_ANDROID && !UNITY_EDITOR
            if (_androidBack != null)
                BackPressed |= System.Threading.Interlocked.Exchange(ref _androidBack.pending, 0) != 0;
#endif
#if UNITY_STANDALONE
            if (_hasTestPointer)
            {
                _hasTestPointer = false;
                (_pointer, PointerDown, PointerHeld, PointerUp, BackPressed) = _testPointer;
            }
            else
#endif
            if (MobileUI && (_finger != -1 || Input.touchCount > 0))
            {
                // Own one finger until release. A second finger must not take over
                // a drag or turn a cancelled system gesture into a new tap.
                PointerDown = PointerHeld = PointerUp = false;
                _pointer = NoPointer;
                for (int i = 0; i < Input.touchCount; ++i)
                {
                    Touch touch = Input.GetTouch(i);
                    if (_finger == -1 ? touch.phase != TouchPhase.Began : touch.fingerId != _finger)
                        continue;
                    if (touch.phase == TouchPhase.Canceled) break;
                    PointerDown = touch.phase == TouchPhase.Began;
                    PointerUp = touch.phase == TouchPhase.Ended;
                    PointerHeld = !PointerUp;
                    _finger = touch.fingerId;
                    _pointer = CanvasPoint(touch.position);
                    break;
                }
                if (!PointerHeld) _finger = -1;
            }
            else
            {
                PointerDown = Input.GetMouseButtonDown(0);
                PointerHeld = Input.GetMouseButton(0);
                PointerUp = Input.GetMouseButtonUp(0);
                _pointer = MobileUI && !PointerHeld && !PointerDown && !PointerUp
                    ? NoPointer : CanvasPoint(Input.mousePosition);
            }

            if (ScaledDialog) _pointer = DialogCenter + (_pointer - DialogCenter) / DialogScale;
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) SuspendMobileInput();
        }

        private void OnApplicationFocus(bool focused)
        {
            // A desktop QA player can be driven while another test has focus.
            if (!focused && (!_qa || Application.isMobilePlatform)) SuspendMobileInput();
        }

        private void SetMatchAwake(bool playing)
        {
            // Spectating can span an entire match without a single touch.
            if (!MobileUI || playing == _keepingAwake || !Application.isMobilePlatform) return;
            Screen.sleepTimeout = playing ? SleepTimeout.NeverSleep : SleepTimeout.SystemSetting;
            _keepingAwake = playing;
        }

        private void SuspendMobileInput()
        {
            if (!MobileUI) return;
            SetMatchAwake(false);
            EndVolumeDrag();
            _finger = _labSave = -1;
            _labDrag = null;
            _pointer = NoPointer;
            PointerDown = PointerHeld = PointerUp = _aimGesture = false;
            if (_page == Page.Launch) _pauseAfterLaunch = true;
            if (_battle != null && !ShowingResults && (_page == Page.Match || _page == Page.Replay || _page == Page.NewSeed))
                OpenPage(Page.Pause);
        }

        private bool HandleVolumeDrag()
        {
            if (PointerDown)
            {
                EndVolumeDrag();
                for (int i = 1; i <= 2; ++i)
                {
                    Rect row = Row(i);
                    if (new Rect(row.x + 185, row.y, 106, row.height).Contains(_pointer)) _volumeDrag = i;
                }
            }
            if (_volumeDrag < 0) return false;
            if (PointerDown || PointerHeld || PointerUp)
            {
                int value = Mathf.Clamp(Mathf.CeilToInt((_pointer.x - Row(_volumeDrag).x - 185) / 10.6f), 0, 10);
                int delta = value - (_volumeDrag == 1 ? _music : _effects);
                if (_muted && value > 0) ToggleMute();
                if (delta != 0) AdjustSetting(_volumeDrag, delta);
                SelectRow(_volumeDrag);
            }
            if (!PointerHeld) EndVolumeDrag();
            return true;
        }

        private void HandleMobileControls()
        {
            MatchViewport(out float fit, out Vector2 origin);
            _hoverBtn = -1;
            if (!_hudVisible)
            {
                if (PointerDown && _pointer.x < origin.x + ArenaView.OriginX * fit) ToggleHud();
                return;
            }
            if (!PointerDown && !PointerHeld) return;
            for (int i = 0; i < TouchButtons.Length; ++i)
            {
                if (!MobileButton(origin.x, i).Contains(_pointer)) continue;
                _hoverBtn = TouchButtons[i];
                if (!PointerDown) return;
                if (_hoverBtn == BtnRestart || _hoverBtn == BtnNewSeed)
                {
                    OpenPage(_hoverBtn == BtnRestart ? Page.Replay : Page.NewSeed, 1);
                    return;
                }
                if (_hoverBtn == BtnHide) _restoreHintUntil = Time.unscaledTime + 2.5f;
                ActivateButton(_hoverBtn);
                return;
            }
        }

        // Only a tap that started inside the arena may lock a target. A held or
        // dragged finger controls aim until lifted, even when it began on a core.
        private void ReadAimGesture(bool inside, out bool tap)
        {
            tap = false;
            if (PointerDown)
            {
                _aimGesture = inside;
                if (inside)
                {
                    _aimStart = _pointer;
                    _aimStartTime = Time.unscaledTime;
                    _aimStartFrame = Time.frameCount;
                    _aimMoved = false;
                    _lockedBeforeTouch = _focusTarget;
                    _focusTarget = -1;
                }
            }
            if (!_aimGesture) return;
            if ((_pointer - _aimStart).sqrMagnitude > 100f) _aimMoved = true;
            // Unity can deliver Began and Ended in consecutive updates even
            // if the tap took only a few milliseconds. A long render between
            // those updates is not evidence that the player held the finger.
            bool brief = Time.frameCount - _aimStartFrame <= 1 || Time.unscaledTime - _aimStartTime <= .4f;
            tap = PointerUp && inside && !_aimMoved && brief;
            if (!PointerHeld) _aimGesture = false;
        }

        private static Rect MobileButton(float playfieldX, int index) =>
            new Rect(playfieldX - MobileRailWidth, 61 + 66 * index, MobileRailWidth, 66);

        private void DrawMobileControls()
        {
            MatchViewport(out float fit, out Vector2 origin);
            if (!_hudVisible)
            {
                if (Time.unscaledTime < _restoreHintUntil)
                {
                    Rect hint = new Rect(origin.x + 186 * fit - 98, 12, 196, 29);
                    Box(hint, Color.white, _rail);
                    Word(hint, "轻点左侧弹珠区恢复操作栏", 12, Gold);
                }
                return;
            }

            EnsureStyles();
            float x = origin.x - MobileRailWidth;
            Rect panel = new Rect(x + 2, 8, MobileRailWidth - 4, RefH - 16);
            GUI.color = new Color(.018f, .049f, .105f, .94f);
            _stripBgStyle.Draw(panel, false, false, false, false);
            GUI.color = Fade(Mist, .35f);
            _stripBorderStyle.Draw(panel, false, false, false, false);
            int seconds = Mathf.Max(0, Mathf.FloorToInt(_battle.time / BasePace));
            if (seconds != _cachedSeconds)
            {
                _cachedSeconds = seconds;
                _infoText = string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", seconds / 60, seconds % 60);
            }
            Word(new Rect(x, 14, MobileRailWidth, 17), "对局时间", 10.5f, Mist);
            Word(new Rect(x, 30, MobileRailWidth, 23), _infoText, _infoText.Length > 6 ? 12f : 14f, Gold, true);
            Box(new Rect(x + 12, 57, MobileRailWidth - 24, 1), Fade(Gold, .52f));

            for (int i = 0; i < TouchButtons.Length; ++i)
            {
                int id = TouchButtons[i];
                Rect area = MobileButton(origin.x, i);
                Rect b = new Rect(area.x + 7, area.y + 4, area.width - 14, area.height - 8);
                bool lit = id == _hoverBtn;
                Color label = lit ? Ink : Pearl;
                Color icon = lit ? Ink : id == BtnMute && _muted ? Mist : Gold;
                GUI.color = lit ? Gold : new Color(.26f, .47f, .70f, .24f);
                _btnBgStyle.Draw(b, false, false, false, false);
                DrawMobileIcon(id, b.center.x, b.y + 17, icon);
                string text = id switch {
                    BtnPause => "暂停", BtnSpeedCycle => "倍速", BtnMute => _muted ? "静音" : "声音",
                    BtnRestart => "重开", BtnNewSeed => "新局", _ => "隐藏"
                };
                Word(new Rect(b.x, b.y + 29, b.width, 23), text, 13.6f, label, true);
            }
        }

        private void DrawMobileIcon(int id, float x, float y, Color c)
        {
            switch (id)
            {
                case BtnPause:
                    Box(new Rect(x - 6, y - 6, 4, 13), c);
                    Box(new Rect(x + 2, y - 6, 4, 13), c);
                    break;
                case BtnSpeedCycle:
                    Word(new Rect(x - 24, y - 10, 48, 20), Rates[_speedIndex], 16, c, true);
                    break;
                case BtnMute:
                    DrawSoundBars(x, y, c, 1.35f);
                    break;
                case BtnRestart:
                    for (int i = 0; i < 12; ++i)
                    {
                        float a = (i * 22.5f - 180) * Mathf.Deg2Rad;
                        Stroke(x + 7 * Mathf.Cos(a), y + 7 * Mathf.Sin(a), 3.1f, i * 22.5f - 78.75f, 1.7f, c);
                    }
                    Stroke(x - 7, y + 1, 5, -135, 1.7f, c);
                    Stroke(x - 7, y + 1, 5, -45, 1.7f, c);
                    break;
                case BtnNewSeed:
                    Box(new Rect(x - 8, y - 1, 16, 2), c);
                    Box(new Rect(x - 1, y - 8, 2, 16), c);
                    break;
                case BtnHide:
                    for (int side = -1; side <= 1; side += 2)
                    {
                        Stroke(x - 4, y, 9, side * 45, 2, c);
                        Stroke(x + 2, y, 9, side * 45, 2, c);
                    }
                    break;
            }
        }
    }
}
