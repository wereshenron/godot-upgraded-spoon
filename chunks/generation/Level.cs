using Godot;
using upgradedspoon.globals;
using upgradedspoon.world;

namespace upgradedspoon.chunks.generation;

public partial class Level : Node3D
{
    [Export] public SpawnPoint SpawnPoint { get; set; }
    [Export] public LevelGenerator LevelGenerator { get; set; }
    [Export] public ulong ManualSeed { get; set; }

    private ulong _seed;

    public override void _Ready()
    {
        var gameManager = GameManager.Instance;

        _seed = ManualSeed != 0 ? ManualSeed : gameManager.RNG.Seed;

        // Long hallway seed = 4911175833136552360
        GD.Print(_seed);
        LevelGenerator.Generate(
            gameManager.ChunkRegistry.FixedStart,
            gameManager.ChunkRegistry.Chunks,
            gameManager.ChunkRegistry.Caps,
            _seed
        );
    }
}