using System;

namespace Xiaosu.UI
{
    /// <summary>
    /// Simple user-set rest timer (FUMI-50 CTRL-01). 0 minutes disables it. The host only
    /// speaks the reminder when the user enabled proactive conversation in preferences.
    /// </summary>
    public sealed class RestReminder
    {
        private float _elapsedSeconds;

        public int IntervalMinutes { get; private set; }

        public bool Enabled
        {
            get { return IntervalMinutes > 0; }
        }

        public float SecondsRemaining
        {
            get
            {
                if (IntervalMinutes <= 0) return 0f;
                float remaining = IntervalMinutes * 60f - _elapsedSeconds;
                return remaining > 0f ? remaining : 0f;
            }
        }

        public void SetIntervalMinutes(int minutes)
        {
            IntervalMinutes = minutes < 0 ? 0 : minutes;
            _elapsedSeconds = 0f;
        }

        public void Reset()
        {
            _elapsedSeconds = 0f;
        }

        /// <summary>Returns true once per elapsed interval.</summary>
        public bool Tick(float deltaTime)
        {
            if (IntervalMinutes <= 0) return false;
            if (deltaTime < 0f) deltaTime = 0f;

            _elapsedSeconds += deltaTime;
            float threshold = IntervalMinutes * 60f;
            if (_elapsedSeconds < threshold) return false;

            _elapsedSeconds -= threshold;
            if (_elapsedSeconds > threshold) _elapsedSeconds = 0f;
            return true;
        }
    }
}
