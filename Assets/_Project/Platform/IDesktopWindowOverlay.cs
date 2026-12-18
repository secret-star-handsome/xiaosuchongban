using System;

namespace Xiaosu.Platform
{
    /// <summary>
    /// Optional extension of <see cref="IDesktopWindow"/> for a desktop pet overlay:
    /// window styling, hit-region click-through, raw pointer drag, real-window top-edge
    /// attachment/follow, and lifecycle/settings. Implementations live in the Platform
    /// assembly and must not reference UnityEngine.
    /// </summary>
    public interface IDesktopWindowOverlay : IDesktopWindow
    {
        bool IsInitialized { get; }

        bool IsAttached { get; }

        void Initialize(DesktopWindowSettings settings);

        void Tick(float deltaTime);

        /// <summary>
        /// Current pointer position normalized against the client rectangle (0..1, y down).
        /// Values may fall outside 0..1 when the pointer is outside the window. Returns false
        /// when the platform cannot report a pointer position.
        /// </summary>
        bool TryGetPointerNormalized(out float normalizedX, out float normalizedY);

        /// <summary>
        /// Temporarily allow the window to take keyboard focus (used while the chat input
        /// is being edited). When false the window stays WS_EX_NOACTIVATE.
        /// </summary>
        void SetActivatable(bool enabled);

        /// <summary>Move the pet back to its default desktop corner and detach from any target.</summary>
        void ResetPosition();

        event Action<DesktopWindowEvent> StateChanged;
    }
}
