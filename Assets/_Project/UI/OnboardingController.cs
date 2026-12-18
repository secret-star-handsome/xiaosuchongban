using System;
using Xiaosu.Core;

namespace Xiaosu.UI
{
    public enum OnboardingStage
    {
        Welcome = 0,
        Egg = 1,
        Hatching = 2,
        Companion = 3
    }

    /// <summary>
    /// First-run flow state machine (FUMI-50): Welcome (optional preferences, can skip)
    /// -> Egg -> Hatching -> Companion. Pure C# so EditMode tests can cover both paths.
    /// </summary>
    public sealed class OnboardingController
    {
        private OnboardingStage _stage = OnboardingStage.Welcome;

        public OnboardingStage Stage
        {
            get { return _stage; }
        }

        public bool PreferencesSubmitted { get; private set; }

        public CompanionPreferences Preferences { get; private set; } = new CompanionPreferences();

        public event Action<OnboardingStage> StageChanged;

        public bool SubmitPreferences(CompanionPreferences preferences)
        {
            if (_stage != OnboardingStage.Welcome) return false;
            Preferences = preferences ?? new CompanionPreferences();
            PreferencesSubmitted = true;
            Set(OnboardingStage.Egg);
            return true;
        }

        public bool SkipPreferences()
        {
            if (_stage != OnboardingStage.Welcome) return false;
            Preferences = new CompanionPreferences();
            PreferencesSubmitted = false;
            Set(OnboardingStage.Egg);
            return true;
        }

        public bool OpenEgg()
        {
            if (_stage != OnboardingStage.Egg) return false;
            Set(OnboardingStage.Hatching);
            return true;
        }

        public bool CompleteHatch()
        {
            if (_stage != OnboardingStage.Hatching) return false;
            Set(OnboardingStage.Companion);
            return true;
        }

        public bool CancelHatch()
        {
            if (_stage != OnboardingStage.Hatching) return false;
            Set(OnboardingStage.Egg);
            return true;
        }

        public void Reset()
        {
            Preferences = new CompanionPreferences();
            PreferencesSubmitted = false;
            Set(OnboardingStage.Welcome);
        }

        private void Set(OnboardingStage stage)
        {
            if (_stage == stage) return;
            _stage = stage;
            Action<OnboardingStage> handler = StageChanged;
            if (handler != null) handler(stage);
        }
    }
}
