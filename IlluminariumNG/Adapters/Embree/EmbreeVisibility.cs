using System.Reflection;
using System.Runtime.InteropServices;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Adapters.Embree;

internal sealed class EmbreeVisibilityFactory : IRayVisibilityFactory
{
    public IRayVisibility Create(Room room, IReadOnlyList<InteriorElement> elements,
        CancellationToken cancellation = default)
    {
        try
        {
            cancellation.ThrowIfCancellationRequested();
            return new EmbreeVisibility(room, new ShadowGeometry(room, elements, cancellation), cancellation);
        }
        catch (Exception error) when (error is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            throw new RayVisibilityException("Не удалось загрузить Intel Embree 4 или его нативные зависимости.", error);
        }
    }
}

internal sealed unsafe partial class EmbreeVisibility : IRayVisibility
{
    private readonly ShadowGeometry _geometry;
    private readonly double _originX;
    private readonly double _originY;
    private static readonly Native.ProgressMonitor ContinueBuilding = (context, _) =>
        !((CancellationToken)GCHandle.FromIntPtr(context).Target!).IsCancellationRequested;

    private nint _device;
    private nint _scene;

    public EmbreeVisibility(Room room, ShadowGeometry geometry, CancellationToken cancellation)
    {
        _geometry = geometry;
        _originX = room.MinX;
        _originY = room.MinY;
        try
        {
            _device = Native.rtcNewDevice(0);
            Check(_device != 0);
            _scene = Native.rtcNewScene(_device);
            Check(_scene != 0);
            Native.rtcSetSceneFlags(_scene, 1 << 2); // RTC_SCENE_FLAG_ROBUST
            AddMesh([.. geometry.Quads(cancellation)], cancellation);
            CommitScene(cancellation);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void CommitScene(CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!cancellation.CanBeCanceled)
        {
            Native.rtcCommitScene(_scene);
            Check();
            return;
        }

        var context = GCHandle.Alloc(cancellation);
        try
        {
            Native.rtcSetSceneProgressMonitorFunction(_scene, ContinueBuilding, GCHandle.ToIntPtr(context));
            Native.rtcCommitScene(_scene);
            cancellation.ThrowIfCancellationRequested();
            Check();
        }
        finally
        {
            Native.rtcSetSceneProgressMonitorFunction(_scene, null, 0);
            context.Free();
        }
    }

    private void AddMesh(ShadowQuad[] quads, CancellationToken cancellation)
    {
        const int triangle = 0;
        const int index = 0;
        const int vertex = 1;
        const int uint3 = 0x5003;
        const int float3 = 0x9003;
        var mesh = Native.rtcNewGeometry(_device, triangle);
        Check(mesh != 0);
        try
        {
            var vertices = (float*)Native.rtcSetNewGeometryBuffer(mesh, vertex, 0, float3, 12, (nuint)quads.Length * 4);
            var indices = (uint*)Native.rtcSetNewGeometryBuffer(mesh, index, 0, uint3, 12, (nuint)quads.Length * 2);
            Check(vertices != null && indices != null);
            for (var i = 0; i < quads.Length; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                var face = quads[i];
                WriteVertex(vertices, face.A);
                WriteVertex(vertices + 3, face.B);
                WriteVertex(vertices + 6, face.C);
                WriteVertex(vertices + 9, face.D);
                vertices += 12;

                var first = (uint)i * 4;
                indices[0] = first;
                indices[1] = first + 1;
                indices[2] = first + 2;
                indices[3] = first;
                indices[4] = first + 2;
                indices[5] = first + 3;
                indices += 6;
            }

            Native.rtcCommitGeometry(mesh);
            Check(Native.rtcAttachGeometry(_scene, mesh) != uint.MaxValue);
        }
        finally
        {
            Native.rtcReleaseGeometry(mesh);
        }
    }

    private void WriteVertex(float* vertex, ScenePoint point)
    {
        vertex[0] = (float)(point.X - _originX);
        vertex[1] = (float)(point.Y - _originY);
        vertex[2] = (float)point.Z;
    }

    public bool IsBlocked(ScenePoint source, ScenePoint target)
    {
        ObjectDisposedException.ThrowIf(_scene == 0, this);
        var dx = target.X - source.X;
        var dy = target.Y - source.Y;
        var dz = target.Z - source.Z;
        var length = double.Hypot(double.Hypot(dx, dy), dz);
        if (length <= 2 * ShadowGeometry.EndpointTolerance)
            return false;

        // The Embree C ABI requires each single ray to be 16-byte aligned.
        var storage = stackalloc byte[sizeof(Ray) + 15];
        var ray = (Ray*)(((nuint)storage + 15) & ~(nuint)15);
        var inset = ShadowGeometry.EndpointTolerance / length;
        *ray = new Ray
        {
            X = (float)(source.X - _originX),
            Y = (float)(source.Y - _originY),
            Z = (float)source.Z,
            Near = (float)inset,
            Far = Math.Min((float)(1 - inset), float.BitDecrement(1)),
            Dx = (float)dx,
            Dy = (float)dy,
            Dz = (float)dz,
            Mask = uint.MaxValue
        };
        Native.rtcOccluded1(_scene, ray, 0);
        return ray->Far < 0 || _geometry.BlocksDegenerateSegment(source, target, inset);
    }

    private void Check(bool success = true)
    {
        var error = Native.rtcGetDeviceError(_device);
        if (!success || error != 0)
        {
            var detail = Marshal.PtrToStringUTF8(Native.rtcGetDeviceLastErrorMessage(_device));
            throw new RayVisibilityException($"Ошибка Intel Embree 4 ({error}). {detail}");
        }
    }

    public void Dispose()
    {
        if (_scene != 0)
        {
            Native.rtcReleaseScene(_scene);
            _scene = 0;
        }

        if (_device != 0)
        {
            Native.rtcReleaseDevice(_device);
            _device = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Ray
    {
        public float X, Y, Z, Near;
        public float Dx, Dy, Dz, Time;
        public float Far;
        public uint Mask, Id, Flags;
    }

    private static partial class Native
    {
        private const string Library = "embree4";

        static Native()
        {
            NativeLibrary.SetDllImportResolver(typeof(Native).Assembly, Resolve);
        }

        private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
        {
            if (name != Library)
                return 0;

            var fileName = OperatingSystem.IsMacOS() ? "libembree4.dylib" : "embree4.dll";
            var bundled = Path.Combine(AppContext.BaseDirectory, fileName);
            if (File.Exists(bundled))
                return NativeLibrary.Load(bundled);
            if (Environment.GetEnvironmentVariable("ILLUMINARIUM_EMBREE_LIBRARY") is { Length: > 0 } path)
                return NativeLibrary.Load(path);
            return 0;
        }

        [LibraryImport(Library)] public static partial nint rtcNewDevice(nint config);
        [LibraryImport(Library)] public static partial void rtcReleaseDevice(nint device);
        [LibraryImport(Library)] public static partial int rtcGetDeviceError(nint device);
        [LibraryImport(Library)] public static partial nint rtcGetDeviceLastErrorMessage(nint device);
        [LibraryImport(Library)] public static partial nint rtcNewScene(nint device);
        [LibraryImport(Library)] public static partial void rtcReleaseScene(nint scene);
        [LibraryImport(Library)] public static partial void rtcSetSceneFlags(nint scene, int flags);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public delegate bool ProgressMonitor(nint context, double progress);

        [LibraryImport(Library)]
        public static partial void rtcSetSceneProgressMonitorFunction(nint scene, ProgressMonitor? monitor, nint context);
        [LibraryImport(Library)] public static partial void rtcCommitScene(nint scene);
        [LibraryImport(Library)] public static partial nint rtcNewGeometry(nint device, int type);
        [LibraryImport(Library)] public static partial void rtcReleaseGeometry(nint geometry);
        [LibraryImport(Library)]
        public static partial nint rtcSetNewGeometryBuffer(nint geometry, int type, uint slot,
            int format, nuint stride, nuint count);
        [LibraryImport(Library)] public static partial void rtcCommitGeometry(nint geometry);
        [LibraryImport(Library)] public static partial uint rtcAttachGeometry(nint scene, nint geometry);
        [LibraryImport(Library)] public static partial void rtcOccluded1(nint scene, Ray* ray, nint arguments);
    }
}
