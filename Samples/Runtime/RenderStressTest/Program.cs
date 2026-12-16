// This file is part of the Prowl Game Engine
// Licensed under the MIT License. See the LICENSE file in the project root for details.

//
// Render Stress Test
//
// A flat grid of spheres framed so the camera sees all of them, which takes frustum culling out of the picture.
// Two things make it harder: a material per sphere, and moving every sphere every frame.
//
// Arguments:
//   --spheres N                             Spheres to start with, 2000 by default
//   --unique                                Give every sphere its own material
//   --bob                                   Move every sphere every frame
//   --gpu-validation, --no-gpu-validation   Force the Vulkan validation layer on or off, in any build
//   --capture <folder> [warm up frames] [--frames N] [--profile]   Measure, write the results and exit
//
// Measure a Release build.
//

using Prowl.Graphite;
using Prowl.PaperUI;
using Prowl.Runtime;
using Prowl.Runtime.Rendering;
using Prowl.Runtime.Resources;
using Prowl.Samples;
using Prowl.Scribe;
using Prowl.Vector;

using static Prowl.Samples.Sample;

using Material = Prowl.Runtime.Resources.Material;
using VSyncMode = Prowl.Runtime.VSyncMode;

namespace RenderStressTest;

internal class Program
{
    static void Main(string[] args)
    {
        EngineModules.Add<ValidationSwitch>();
        new RenderStressTestGame(args).Run("Render Stress Test", 1600, 900);
    }
}

/// <summary>Turns the validation layer on or off from the command line, so one build measures both.</summary>
public sealed class ValidationSwitch : EngineModule
{
    public override void ConfigureGraphics(ref GraphicsDeviceOptions options, ref VulkanDeviceOptions vulkan)
    {
        foreach (string arg in Environment.GetCommandLineArgs())
        {
            if (arg == "--gpu-validation") options.VulkanValidationLayers = true;
            else if (arg == "--no-gpu-validation") options.VulkanValidationLayers = false;
        }
        Console.WriteLine($"Vulkan validation requested: {options.VulkanValidationLayers}");
    }
}

public sealed class RenderStressTestGame(string[] args) : StationGame
{
    private const float Spacing = 1.5f;
    private const float SphereHeight = 2.5f;
    private const int MaxSpheres = 64000;

    private readonly List<GameObject> _spheres = [];
    private readonly List<Material> _uniqueMaterials = [];
    private Material _shared = null!;
    private Mesh _sphere = null!;
    private GameObject _floor = null!;
    private bool _unique = args.Contains("--unique");
    private bool _bob = args.Contains("--bob");
    private float _time;

    public override string Stats => $"{_spheres.Count:N0} spheres, {RenderStats.Last.DrawCalls} draw calls for {RenderStats.Last.DrawCommands:N0} meshes";

    protected override void Build()
    {
        // Uncapped, as a frame time that follows the display measures the display
        Application.VSync = VSyncMode.Off;
        Application.TargetFrameRate = 0;

        AddStation("Stress", "A grid of spheres that are all on screen.", Float3.Zero);
        SampleScene.Environment.Fog.Mode = FogMode.Off;

        var sun = new GameObject("Sun");
        DirectionalLight light = sun.AddComponent<DirectionalLight>();
        light.CastShadows = true;
        sun.Transform.EulerAngles = new Float3(50f, -30f, 0f);
        Add(sun);

        _shared = Lit(new Color(0.7f, 0.7f, 0.7f, 1f), 0.1f, 0.4f);
        _sphere = Mesh.CreateSphere(0.5f, 8, 16);
        _floor = Add(Model("Floor", Mesh.CreatePlane(1f, 1f), Lit(new Color(0.3f, 0.3f, 0.3f, 1f), 0f, 0.8f), Float3.Zero));

        int at = Array.IndexOf(args, "--spheres");
        SetCount(at >= 0 && at + 1 < args.Length && int.TryParse(args[at + 1], out int count) ? count : 2000);
    }

    protected override void OnStationChanged(int index) => FrameGrid();

    protected override void Tick()
    {
        if (!_bob) return;
        _time += (float)Time.DeltaTime;
        foreach (GameObject sphere in _spheres)
        {
            Float3 p = sphere.Transform.Position;
            p.Y = SphereHeight + MathF.Sin(_time * 2f + (p.X + p.Z) * 0.2f);
            sphere.Transform.Position = p;
        }
    }

    private void SetCount(int count)
    {
        count = Math.Clamp(count, 1, MaxSpheres);
        while (_spheres.Count > count)
        {
            _spheres[^1].Dispose();
            _spheres.RemoveAt(_spheres.Count - 1);
        }
        while (_spheres.Count < count)
            _spheres.Add(Add(Model("Sphere", _sphere, MaterialFor(_spheres.Count), SpiralPosition(_spheres.Count))));
        FrameGrid();
    }

    private void SetUnique(bool unique)
    {
        _unique = unique;
        for (int i = 0; i < _spheres.Count; i++)
            _spheres[i].GetComponent<MeshRenderer>().Material = MaterialFor(i);
    }

    private Material MaterialFor(int index)
    {
        if (!_unique) return _shared;
        while (_uniqueMaterials.Count <= index)
            _uniqueMaterials.Add(Lit(Hue(_uniqueMaterials.Count % 360 / 360f), 0.1f, 0.4f));
        return _uniqueMaterials[index];
    }

    private static Color Hue(float hue)
    {
        float Channel(float offset) => 0.9f * (1f - 0.8f * (1f - Math.Clamp(MathF.Abs((hue + offset) % 1f * 6f - 3f) - 1f, 0f, 1f)));
        return new Color(Channel(0f), Channel(2f / 3f), Channel(1f / 3f), 1f);
    }

    // A square spiral out from the center, so adding spheres leaves the others where they are
    private static Float3 SpiralPosition(int index)
    {
        int ring = Ring(index);
        if (ring == 0) return new Float3(0f, SphereHeight, 0f);
        int t = index - (2 * ring - 1) * (2 * ring - 1), along = t % (2 * ring);
        (int x, int z) = (t / (2 * ring)) switch
        {
            0 => (ring, -ring + 1 + along),
            1 => (ring - 1 - along, ring),
            2 => (-ring, ring - 1 - along),
            _ => (-ring + 1 + along, -ring),
        };
        return new Float3(x * Spacing, SphereHeight, z * Spacing);
    }

    private static int Ring(int index)
    {
        int ring = 0;
        while ((2 * ring + 1) * (2 * ring + 1) <= index) ring++;
        return ring;
    }

    // The floor grows with the grid and the camera pulls back, so every sphere stays on screen
    private void FrameGrid()
    {
        float width = (2 * Ring(_spheres.Count - 1) + 1) * Spacing;
        _floor.Transform.LocalScale = new Float3(width + 40f, 1f, width + 40f);

        float extent = width * 0.5f + 6f;
        float distance = extent / MathF.Tan(MathF.PI / 6f) + 10f;
        float height = extent * 0.55f + SphereHeight;
        MainCamera.FieldOfView = 60f;
        MainCamera.FarClipPlane = distance + extent * 2f + 200f;
        CameraObject.Transform.Position = new Float3(0f, SphereHeight + height, -distance);
        CameraObject.Transform.LookAt(new Float3(0f, SphereHeight, 0f));
    }

    public override void DrawControls(Paper paper, FontFile font)
    {
        Header(paper, font, "Spheres");
        Label(paper, font, $"{_spheres.Count:N0}", 1);
        Button(paper, font, "Double", () => SetCount(_spheres.Count * 2), 2);
        Button(paper, font, "Halve", () => SetCount(_spheres.Count / 2), 3);
        Toggle(paper, font, "Unique materials", _unique, SetUnique, 4);
        Toggle(paper, font, "Move every sphere", _bob, on => _bob = on, 5);
    }
}
