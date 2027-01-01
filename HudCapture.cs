using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace KeyWindow
{
    // Owned by one MTA worker, including disposal. No dispatcher or FrameArrived
    // callback. WGC owns the source frames and we map only the client-area copy.
    internal sealed class HudCapture : IDisposable
    {
        const int Bgra8 = 87, BufferCount = 2;
        const string CaptureNamespace = "Windows.Graphics.Capture.";
        static readonly Guid CaptureItem = new Guid("79c3f95b-31f7-4ec2-a464-632ef5d30760");
        static readonly Guid Texture2D = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        static readonly Guid SurfaceAccess = new Guid("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1");
        static readonly Guid Closable = new Guid("30d5a829-7fa4-4026-83bb-d75bae4ea99e");

        readonly IntPtr window;
        readonly uint processId, threadId;
        IntPtr device, context, winrtDevice, item, pool, session, staging;
        IntPtr borderRequest, borderInfo;
        Size frameSize;
        Box client;
        bool initialized, mapped;
        long lastTimestamp;

        internal HudCapture(IntPtr hwnd, uint pid, int intervalMs = 200)
        {
            window = hwnd;
            processId = pid;
            uint owner;
            threadId = GetWindowThreadProcessId(hwnd, out owner);
            if (threadId == 0 || pid == 0 || owner != pid) throw InvalidWindow();
            Check(RoInitialize(1)); // RO_INIT_MULTITHREADED
            initialized = true;
            try
            {
                CheckWindow();
                CreateItem();
                client = ClientBox();
                RequestBorderAccess();
                CreateDevice();
                CreateSession(intervalMs);
                ValidateGeometry();
                ApplyBorderAccess();
                lastTimestamp = (long)(Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency)) - 1;
                Check(Method<Command>(session, 6)(session)); // StartCapture
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        void CreateItem()
        {
            IntPtr factory = Factory("GraphicsCaptureItem", "3628e81b-3cac-4c60-b7f4-23ce0e0c3356");
            try
            {
                Guid iid = CaptureItem;
                Check(Method<CreateForWindow>(factory, 3)(factory, window, ref iid, out item));
                Check(Method<GetSize>(item, 7)(item, out frameSize));
            }
            finally { Release(ref factory); }
        }

        void CreateDevice()
        {
            // D3D_DRIVER_TYPE_HARDWARE, D3D11_CREATE_DEVICE_BGRA_SUPPORT, SDK version 7.
            Check(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7,
                out device, IntPtr.Zero, out context));
            IntPtr dxgi = Query(device, new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c"));
            IntPtr inspectable = IntPtr.Zero;
            try
            {
                Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out inspectable));
                winrtDevice = Query(inspectable, new Guid("a37624ab-8d5f-4650-9d3e-9eae3d9bc670"));
            }
            finally
            {
                Release(ref inspectable);
                Release(ref dxgi);
            }

            var desc = new TextureDesc {
                Width = client.Right - client.Left, Height = client.Bottom - client.Top,
                MipLevels = 1, ArraySize = 1, Format = Bgra8, SampleCount = 1,
                Usage = 3, CpuAccess = 0x20000 // STAGING, CPU_ACCESS_READ
            };
            Check(Method<CreateTexture>(device, 5)(device, ref desc, IntPtr.Zero, out staging));
        }

        void CreateSession(int intervalMs)
        {
            IntPtr factory = Factory("Direct3D11CaptureFramePool", "589b103f-6bbc-5df5-a991-02e28b3b66d5");
            try
            {
                Check(Method<CreateFreeThreaded>(factory, 6)(factory, winrtDevice, Bgra8,
                    BufferCount, frameSize, out pool));
            }
            finally { Release(ref factory); }

            Check(Method<CreateCaptureSession>(pool, 10)(pool, item, out session));
            IntPtr cursor = Query(session, new Guid("2c39ae40-7d2e-5044-804e-8b6799d4cf9e"), true);
            if (cursor != IntPtr.Zero)
            {
                try { Check(Method<SetBoolean>(cursor, 7)(cursor, 0)); }
                finally { Release(ref cursor); }
            }
            // IGraphicsCaptureSession5. Older versions may only support throttling
            // the readback itself, which is paced by the polling worker.
            IntPtr throttle = Query(session, new Guid("67c0ea62-1f85-5061-925a-239be0ac09cb"), true);
            if (throttle != IntPtr.Zero)
            {
                try { Method<SetMinUpdateInterval>(throttle, 7)(throttle, intervalMs * TimeSpan.TicksPerMillisecond); }
                finally { Release(ref throttle); }
            }
        }

        // Ask Windows for GraphicsCaptureAccessKind.Borderless while the device
        // is being created. A missing API or denied request must not block WGC.
        void RequestBorderAccess()
        {
            IntPtr factory = IntPtr.Zero;
            try
            {
                factory = Factory("GraphicsCaptureAccess", "743ed370-06ec-5040-a58a-901f0f757095");
                Check(Method<RequestAccess>(factory, 6)(factory, 0, out borderRequest));
                borderInfo = Query(borderRequest, new Guid("00000036-0000-0000-c000-000000000046")); // IAsyncInfo
            }
            catch (Exception) { ReleaseBorderRequest(); }
            finally { Release(ref factory); }
        }

        void ApplyBorderAccess()
        {
            if (borderInfo == IntPtr.Zero) return;
            IntPtr options = IntPtr.Zero;
            try
            {
                int status, access;
                Check(Method<GetInt>(borderInfo, 7)(borderInfo, out status));
                if (status == 0) return; // Started: retry on the next frame, never wait for a dialog.
                if (status == 1 && Method<GetInt>(borderRequest, 8)(borderRequest, out access) >= 0 &&
                    access == 4) // Completed and AppCapabilityAccessStatus.Allowed
                {
                    options = Query(session, new Guid("f2cdd966-22ae-5ea1-9596-3a289344c3be"), true);
                    if (options != IntPtr.Zero)
                        Method<SetBoolean>(options, 7)(options, 0); // IGraphicsCaptureSession3.IsBorderRequired
                }
            }
            catch (Exception) { /* Keep the Windows border if the optional API fails. */ }
            finally { Release(ref options); }
            ReleaseBorderRequest();
        }

        void ReleaseBorderRequest()
        {
            Release(ref borderInfo);
            Release(ref borderRequest);
        }

        static InvalidOperationException InvalidWindow()
        {
            return new InvalidOperationException("게임 창 또는 화면 크기가 변경되었습니다.");
        }

        void CheckWindow()
        {
            uint owner;
            if (GetWindowThreadProcessId(window, out owner) != threadId || owner != processId ||
                !IsWindowVisible(window) || IsIconic(window)) throw InvalidWindow();
        }

        Box ClientBox()
        {
            // DWM bounds are physical pixels. Never fall back to a full window
            // when its border or title bar would change the recognition geometry.
            IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
            if (previous == IntPtr.Zero) throw InvalidWindow();
            try
            {
                Rect bounds, rect;
                Point origin = new Point();
                if (!GetClientRect(window, out rect) || !ClientToScreen(window, ref origin))
                    throw InvalidWindow();
                Check(DwmGetWindowAttribute(window, 9, out bounds, Marshal.SizeOf(typeof(Rect))));
                int x = origin.X - bounds.Left, y = origin.Y - bounds.Top;
                if (frameSize.Width != bounds.Right - bounds.Left ||
                    frameSize.Height != bounds.Bottom - bounds.Top ||
                    rect.Right <= 0 || rect.Bottom <= 0 || x < 0 || y < 0 ||
                    x > frameSize.Width - rect.Right || y > frameSize.Height - rect.Bottom)
                    throw InvalidWindow();
                return new Box { Left = x, Top = y, Right = x + rect.Right, Bottom = y + rect.Bottom, Back = 1 };
            }
            finally { SetThreadDpiAwarenessContext(previous); }
        }

        void ValidateGeometry()
        {
            CheckWindow();
            Box now = ClientBox();
            if (now.Left != client.Left || now.Top != client.Top ||
                now.Right != client.Right || now.Bottom != client.Bottom) throw InvalidWindow();
        }

        // pixels is a borrowed, read-only BGRA pointer until the next TryRead or
        // Dispose. SystemRelativeTime and Stopwatch share the QPC time origin.
        internal bool TryRead(out IntPtr pixels, out int stride, out int width, out int height, out long timestampMs)
        {
            if (!initialized) throw new ObjectDisposedException("HudCapture");
            Unmap();
            pixels = IntPtr.Zero;
            stride = width = height = 0;
            timestampMs = 0;
            ValidateGeometry();
            ApplyBorderAccess();
            IntPtr frame = IntPtr.Zero;
            try
            {
                // Drain up to the pool capacity, never looping indefinitely on a
                // fast producer or copying a second frame just to discard it.
                for (int i = 0; i < BufferCount; ++i)
                {
                    IntPtr next;
                    Check(Method<GetObject>(pool, 7)(pool, out next)); // TryGetNextFrame
                    if (next == IntPtr.Zero) break;
                    Close(ref frame);
                    frame = next;
                }
                if (frame == IntPtr.Zero)
                {
                    Check(Method<Command>(device, 39)(device)); // GetDeviceRemovedReason
                    return false;
                }
                Size size;
                Check(Method<GetSize>(frame, 8)(frame, out size));
                if (size.Width != frameSize.Width || size.Height != frameSize.Height) throw InvalidWindow();
                long ticks;
                Check(Method<GetTime>(frame, 7)(frame, out ticks));
                long ms = ticks / TimeSpan.TicksPerMillisecond;
                if (ms <= lastTimestamp) return false;
                Mapped data = CopyClient(frame);
                ValidateGeometry();
                pixels = data.Pixels;
                stride = data.RowPitch;
                width = client.Right - client.Left;
                height = client.Bottom - client.Top;
                timestampMs = lastTimestamp = ms;
                return true;
            }
            finally { Close(ref frame); }
        }

        Mapped CopyClient(IntPtr frame)
        {
            IntPtr surface = IntPtr.Zero, access = IntPtr.Zero, texture = IntPtr.Zero;
            try
            {
                Check(Method<GetObject>(frame, 6)(frame, out surface)); // Surface
                access = Query(surface, SurfaceAccess);
                Guid iid = Texture2D;
                Check(Method<GetInterface>(access, 3)(access, ref iid, out texture));
                TextureDesc desc;
                Method<GetDesc>(texture, 10)(texture, out desc);
                if (desc.Width < frameSize.Width || desc.Height < frameSize.Height ||
                    desc.Format != Bgra8 || desc.SampleCount != 1) throw InvalidWindow();
                Method<CopyRegion>(context, 46)(context, staging, 0, 0, 0, 0, texture, 0, ref client);
                Mapped data;
                Check(Method<Map>(context, 14)(context, staging, 0, 1, 0, out data)); // D3D11_MAP_READ
                mapped = true;
                if (data.Pixels == IntPtr.Zero || data.RowPitch < (client.Right - client.Left) * 4)
                    throw InvalidWindow();
                return data;
            }
            finally
            {
                Release(ref texture);
                Release(ref access);
                Release(ref surface);
            }
        }

        void Unmap()
        {
            if (!mapped) return;
            Method<UnmapResource>(context, 15)(context, staging, 0);
            mapped = false;
        }

        public void Dispose()
        {
            if (!initialized) return;
            initialized = false;
            Unmap();
            ReleaseBorderRequest();
            Close(ref session);
            Close(ref pool);
            Release(ref item);
            Release(ref staging);
            Close(ref winrtDevice);
            Release(ref context);
            Release(ref device);
            RoUninitialize();
        }

        // The Framework compiler has no WinRT projection reference. Use the SDK
        // ABI directly. Slots start at 3 for IUnknown and 6 for IInspectable.
        static T Method<T>(IntPtr target, int slot) where T : class
        {
            IntPtr entry = Marshal.ReadIntPtr(Marshal.ReadIntPtr(target), slot * IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(entry, typeof(T));
        }

        static void Check(int result)
        {
            if (result < 0) Marshal.ThrowExceptionForHR(result, new IntPtr(-1));
        }

        static IntPtr Factory(string name, string iid)
        {
            Guid id = new Guid(iid);
            string fullName = CaptureNamespace + name;
            IntPtr text, factory;
            Check(WindowsCreateString(fullName, fullName.Length, out text));
            try
            {
                Check(RoGetActivationFactory(text, ref id, out factory));
                return factory;
            }
            finally { WindowsDeleteString(text); }
        }

        static IntPtr Query(IntPtr source, Guid iid, bool optional = false)
        {
            IntPtr result;
            int hr = Marshal.QueryInterface(source, ref iid, out result);
            if (optional && hr == unchecked((int)0x80004002)) return IntPtr.Zero;
            Check(hr);
            return result;
        }

        static void Release(ref IntPtr obj)
        {
            if (obj == IntPtr.Zero) return;
            Marshal.Release(obj);
            obj = IntPtr.Zero;
        }

        static void Close(ref IntPtr obj)
        {
            if (obj == IntPtr.Zero) return;
            IntPtr close;
            Guid iid = Closable;
            if (Marshal.QueryInterface(obj, ref iid, out close) >= 0)
            {
                Method<Command>(close, 6)(close); // IClosable.Close
                Release(ref close);
            }
            Release(ref obj);
        }

        [StructLayout(LayoutKind.Sequential)] struct Size { public int Width, Height; }
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct Box { public int Left, Top, Front, Right, Bottom, Back; }
        [StructLayout(LayoutKind.Sequential)] struct Mapped { public IntPtr Pixels; public int RowPitch, DepthPitch; }
        [StructLayout(LayoutKind.Sequential)]
        struct TextureDesc
        {
            public int Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality;
            public int Usage, BindFlags, CpuAccess, MiscFlags;
        }

        delegate int Command(IntPtr self);
        delegate int GetObject(IntPtr self, out IntPtr value);
        delegate int GetInt(IntPtr self, out int value);
        delegate int GetTime(IntPtr self, out long ticks);
        delegate int GetSize(IntPtr self, out Size value);
        delegate int GetInterface(IntPtr self, ref Guid iid, out IntPtr value);
        delegate int CreateForWindow(IntPtr self, IntPtr hwnd, ref Guid iid, out IntPtr value);
        delegate int CreateFreeThreaded(IntPtr self, IntPtr device, int format, int count, Size size, out IntPtr value);
        delegate int CreateCaptureSession(IntPtr self, IntPtr item, out IntPtr value);
        delegate int RequestAccess(IntPtr self, int kind, out IntPtr operation);
        delegate int SetBoolean(IntPtr self, byte enabled);
        delegate int SetMinUpdateInterval(IntPtr self, long ticks);
        delegate int CreateTexture(IntPtr self, ref TextureDesc desc, IntPtr initialData, out IntPtr texture);
        delegate void GetDesc(IntPtr self, out TextureDesc desc);
        delegate void CopyRegion(IntPtr self, IntPtr dst, int subresource, int x, int y, int z,
            IntPtr src, int srcSubresource, ref Box box);
        delegate int Map(IntPtr self, IntPtr resource, int index, int mode, int flags, out Mapped mapped);
        delegate void UnmapResource(IntPtr self, IntPtr resource, int index);

        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref Point point);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out Rect rect, int size);
        [DllImport("combase.dll")] static extern int RoInitialize(int type);
        [DllImport("combase.dll")] static extern void RoUninitialize();
        [DllImport("combase.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int WindowsCreateString(string text, int length, out IntPtr value);
        [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr text);
        [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr text, ref Guid iid, out IntPtr value);
        [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr device);
        [DllImport("d3d11.dll")]
        static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, int flags,
            IntPtr levels, int count, int sdk, out IntPtr device, IntPtr level, out IntPtr context);
    }
}
