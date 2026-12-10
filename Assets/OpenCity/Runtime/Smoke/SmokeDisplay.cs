using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace OpenCity.Smoke
{
    /// <summary>
    /// The off-screen "screen" of a headless smoke (--offscreen; the process is started with its window hidden, SW_HIDE).
    /// The player has its real D3D12 device but nothing it presents is ever seen, and Unity's render loop skips the
    /// cameras of a hidden window. Every base camera that would draw to the display draws into <see cref="Target"/>
    /// instead, a render texture of the size the window would have had (-screen-width x -screen-height), through the
    /// tier's own URP asset, post-processing included. Screenshots and pixel checks read that texture back.
    /// (-batchmode is no way out: a Unity 6 player in batch mode forces the Null graphics device and draws nothing.) Cameras made later (a route's chase camera, a loaded scene's camera) are redirected
    /// every frame before rendering; Screen Space Overlay canvases, which only ever draw to the display, are switched to
    /// Screen Space Camera on the top camera. If the render loop does not render the redirected cameras on its own, the
    /// display renders them itself at the end of each frame (<see cref="ManualRender"/>; recorded in results.json).
    /// </summary>
    [DefaultExecutionOrder(32000)]
    public sealed class SmokeDisplay : MonoBehaviour
    {
        /// <summary>The display of a headless smoke, or null (a windowed one).</summary>
        public static SmokeDisplay Active { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Active = null;

        public RenderTexture Target { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        /// <summary>Frames in which the render loop rendered at least one camera into <see cref="Target"/> on its own.</summary>
        public int LoopFrames { get; private set; }
        /// <summary>Frames the display rendered itself because the loop did not (0 when the loop works).</summary>
        public int ManualFrames { get; private set; }
        public bool ManualRender { get; private set; }
        public int CamerasRedirected { get; private set; }
        public int CanvasesMoved { get; private set; }

        int frames, loopFrameStamp = -1, manualFrameStamp = -1;
        bool canvasScanDue = true;
        Camera[] cameras = new Camera[8];

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        static uint ownPid;
        static bool anyVisible;

        [AOT.MonoPInvokeCallback(typeof(EnumWindowsProc))]
        static bool VisitWindow(IntPtr hwnd, IntPtr lParam)
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == ownPid && IsWindowVisible(hwnd)) { anyVisible = true; return false; }
            return true;
        }
#endif

        /// <summary>Does this process have a visible top-level window right now? null where it cannot tell (not Windows).</summary>
        public static bool? OwnWindowVisible()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            try
            {
                ownPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
                anyVisible = false;
                EnumWindows(VisitWindow, IntPtr.Zero);
                return anyVisible;
            }
            catch { return null; }
#else
            return null;
#endif
        }

        /// <summary>
        /// The format of <see cref="Target"/>. URP renders a camera that targets a texture in that texture's own format: it
        /// takes the place of the camera's internal colour buffer. An 8-bit target therefore clamped the scene to 1.0 before
        /// bloom and tonemapping (white walls 228 instead of 240, measured 2026-12-10). The tiers' internal buffer is HDR at
        /// 32 bits (B10G11R11), so the target is too; <see cref="ReadTarget"/> encodes it to sRGB bytes like the back buffer.
        /// </summary>
        public static GraphicsFormat TargetFormat =>
            SystemInfo.IsFormatSupported(GraphicsFormat.B10G11R11_UFloatPack32, GraphicsFormatUsage.Render) ? GraphicsFormat.B10G11R11_UFloatPack32 : GraphicsFormat.R8G8B8A8_SRGB;

        public static SmokeDisplay Create(GameObject host, int width, int height)
        {
            var display = host.AddComponent<SmokeDisplay>();
            display.Width = width;
            display.Height = height;
            display.Target = new RenderTexture(new RenderTextureDescriptor(width, height, TargetFormat, GraphicsFormat.D24_UNorm_S8_UInt)) { name = "SmokeDisplay", antiAliasing = 1 };
            display.Target.Create();
            display.readable = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "SmokeDisplay.read" };
            display.readable.Create();
            Active = display;
            return display;
        }

        RenderTexture readable;

        /// <summary>
        /// <see cref="Target"/> as 8-bit sRGB, the bytes the back buffer would hold: a blit into an sRGB texture encodes the
        /// linear values on write, as the swap chain's sRGB view does. Read it back right away (it is reused).
        /// </summary>
        public RenderTexture ReadTarget()
        {
            if (Target.graphicsFormat == readable.graphicsFormat) return Target;
            Graphics.Blit(Target, readable);
            return readable;
        }

        void OnEnable()
        {
            RenderPipelineManager.beginContextRendering += OnBeginContext;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        void OnDisable()
        {
            RenderPipelineManager.beginContextRendering -= OnBeginContext;
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        void OnDestroy()
        {
            if (Active == this) Active = null;
            if (Target != null) { Target.Release(); Destroy(Target); }
            if (readable != null) { readable.Release(); Destroy(readable); }
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode) => canvasScanDue = true;

        void LateUpdate()
        {
            frames++;
            SmokeWindowGuard.Tick();
            Redirect();
            if (canvasScanDue || frames % 30 == 0) { canvasScanDue = false; MoveOverlayCanvases(); }
            // Two frames with redirected cameras and no rendering by the loop: render them here from now on. The loop may
            // have drawn an early frame before the window was hidden (seen once: loopFrames 1, then a black shot), so
            // this looks at the last frames, not at whether the loop ever drew.
            if (!ManualRender && frames > 3 && CamerasRedirected > 0 && Time.frameCount - loopFrameStamp > 2)
            {
                ManualRender = true;
                Debug.Log("[smoke] headless: the render loop does not draw the off-screen cameras; rendering them at the end of each frame");
                StartCoroutine(EndOfFrames());
            }
        }

        /// <summary>Points every enabled base camera that targets the display at <see cref="Target"/>.</summary>
        void Redirect()
        {
            int n = Camera.allCamerasCount;
            if (cameras.Length < n) cameras = new Camera[n * 2];
            n = Camera.GetAllCameras(cameras);
            for (int i = 0; i < n; i++)
            {
                var cam = cameras[i];
                if (cam == null || cam.targetTexture != null || cam.cameraType != CameraType.Game) continue;
                if (cam.TryGetComponent<UniversalAdditionalCameraData>(out var data) && data.renderType == CameraRenderType.Overlay) continue;
                cam.targetTexture = Target;
                CamerasRedirected++;
            }
            Array.Clear(cameras, 0, n);
        }

        void OnBeginContext(ScriptableRenderContext context, List<Camera> list)
        {
            if (manualFrameStamp == Time.frameCount) return; // our own render request
            foreach (var cam in list)
            {
                if (cam != null && cam.targetTexture == Target) { if (loopFrameStamp != Time.frameCount) { loopFrameStamp = Time.frameCount; LoopFrames++; } return; }
            }
        }

        /// <summary>
        /// Makes sure <see cref="Target"/> holds this frame. Call after WaitForEndOfFrame, before reading it back. With the
        /// render loop working this does nothing; otherwise it renders the redirected cameras by depth, once per frame.
        /// </summary>
        public void EnsureRendered()
        {
            if (!ManualRender || manualFrameStamp == Time.frameCount) return;
            manualFrameStamp = Time.frameCount;
            Redirect();
            int n = Camera.allCamerasCount;
            if (cameras.Length < n) cameras = new Camera[n * 2];
            n = Camera.GetAllCameras(cameras);
            var list = new List<Camera>();
            for (int i = 0; i < n; i++) if (cameras[i] != null && cameras[i].targetTexture == Target) list.Add(cameras[i]);
            Array.Clear(cameras, 0, n);
            list.Sort((a, b) => a.depth.CompareTo(b.depth));
            foreach (var cam in list)
            {
                var request = new RenderPipeline.StandardRequest { destination = Target };
                if (RenderPipeline.SupportsRenderRequest(cam, request)) RenderPipeline.SubmitRenderRequest(cam, request);
                else cam.Render();
            }
            ManualFrames++;
        }

        /// <summary>A manual display renders every frame, not only when a shot is taken: the frame counters see the work.</summary>
        System.Collections.IEnumerator EndOfFrames()
        {
            var end = new WaitForEndOfFrame();
            while (true)
            {
                yield return end;
                EnsureRendered();
            }
        }

        /// <summary>
        /// Screen Space Overlay canvases draw straight to the display, after every camera, so a headless display would
        /// miss them. They are moved onto the highest base camera as Screen Space Camera canvases just in front of its
        /// near plane: the same layout (the canvas scales to the camera's pixel size), drawn into <see cref="Target"/>.
        /// </summary>
        void MoveOverlayCanvases()
        {
            Camera top = null;
            int n = Camera.allCamerasCount;
            if (cameras.Length < n) cameras = new Camera[n * 2];
            n = Camera.GetAllCameras(cameras);
            for (int i = 0; i < n; i++)
                if (cameras[i] != null && cameras[i].targetTexture == Target && (top == null || cameras[i].depth > top.depth)) top = cameras[i];
            Array.Clear(cameras, 0, n);
            if (top == null) return;
            foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!canvas.isRootCanvas || canvas.renderMode != RenderMode.ScreenSpaceOverlay) continue;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = top;
                canvas.planeDistance = top.nearClipPlane + 0.01f;
                CanvasesMoved++;
            }
        }
    }
}
