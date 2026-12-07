using System.Collections.Generic;
using System.Linq;
using Godot;
using upgradedspoon.globals;
using upgradedspoon.interactables;

namespace upgradedspoon.chunks.generation;

[GlobalClass]
public partial class LevelGenerator : Node3D
{
	[Export] public PackedScene DoorScene { get; set; }

	/// Hard cap on total rooms, including cap chunks.
	[Export]
	public int MaxRooms { get; set; } = 12;

	[Export] public Level Level { get; set; }

	private readonly Dictionary<ChunkBase, Aabb> _live = new();
	private readonly RandomNumberGenerator _rng = new();

	// Connectors that still need something attached.
	private readonly List<(ChunkBase room, Connector conn)> _open = [];

	// Connectors where growth failed (or the budget ran out). These get capped.
	private readonly List<(ChunkBase room, Connector conn)> _toCap = [];

	public override void _Ready()
	{
		if (Level == null) return;
		GameManager.Instance.ActiveLevel = Level;
	}

	public void Generate(IReadOnlyList<ChunkData> fixedStart, IReadOnlyList<ChunkData> pool,
		IReadOnlyList<ChunkData> caps, ulong seed)
	{
		_rng.Seed = seed;
		_live.Clear();
		_open.Clear();
		_toCap.Clear();

		// 1. Fixed start
		var firstData = fixedStart[0];
		var first = firstData.ChunkScene.Instantiate<ChunkBase>();
		first.ChunkData = firstData;
		AddChild(first);
		_live[first] = GlobalTransform * first.Transform * first.LocalBounds;
		RegisterOpen(first, except: null);

		foreach (var data in fixedStart.Skip(1))
		{
			if (_open.Count == 0) break;
			var (room, conn) = _open[0];
			_open.RemoveAt(0);
			if (!Link(room, conn, [data], int.MaxValue))
				GD.PushError($"Fixed chunk {data.ResourcePath} didn't fit");
		}

		// 2. Random growth. Stop when we hit MaxRooms or run out of open connectors.
		//    Every open/pending connector will need a cap later, so reserve room for them.
		while (_open.Count > 0)
		{
			var i = _rng.RandiRange(0, _open.Count - 1); // use 0 for BFS-ish, Count-1 for long corridors
			var (room, conn) = _open[i];
			// var data = pool.Where();
			_open.RemoveAt(i);

			// rooms after placing = live + 1 + reserved caps + (newConnectors) <= MaxRooms
			var reserved = _open.Count + _toCap.Count;
			var allowedNewOpen = MaxRooms - _live.Count - 1 - reserved;

			if (allowedNewOpen < 0 || !Link(room, conn, pool, allowedNewOpen))
				_toCap.Add((room, conn));
		}

		// 3. Cap everything that's left.
		foreach (var (room, conn) in _toCap)
		{
			if (Link(room, conn, caps, int.MaxValue)) continue;

			// No cap fit: seal it with a prop door so there's no open end.f
			var door = CreateDoor(room, conn);
			door.Lock();
		}

		_toCap.Clear();
	}

	private void RegisterOpen(ChunkBase room, Connector except)
	{
		foreach (var c in room.GetConnectors().Where(c => c != except))
			_open.Add((room, c));
	}

	private Door CreateDoor(ChunkBase room, Connector conn)
	{
		var door = DoorScene.Instantiate<Door>();
		room.AddChild(door);
		door.GlobalTransform = conn.GlobalTransform;
		door.Room[0] = room;
		door.Conn[0] = conn;
		return door;
	}

	/// Tries to attach a random chunk from `source` to `anchor`. On success, adds the chunk,
	/// creates the door between them, and queues the new chunk's other connectors.
	/// `maxNewOpen` limits how many unconnected connectors the new chunk may add.
	private bool Link(ChunkBase anchorRoom, Connector anchor, IReadOnlyList<ChunkData> source, int maxNewOpen)
	{
		if (source == null || source.Count == 0) return false;

		for (var i = 0; i < 8; i++)
		{
			var chunkData = source[_rng.RandiRange(0, source.Count - 1)];
			var chunk = chunkData.ChunkScene.Instantiate<ChunkBase>();
			chunk.ChunkData = chunkData;
			var connectors = chunk.GetConnectors().ToList();
			var fits = connectors.Where(c => c.Size == anchor.Size).ToList();

			if (fits.Count > 0 && connectors.Count - 1 <= maxNewOpen)
			{
				var mine = fits[_rng.RandiRange(0, fits.Count - 1)];
				var flip = new Transform3D(new Basis(Vector3.Up, Mathf.Pi), Vector3.Zero);
				chunk.Transform = anchor.GlobalTransform * flip * mine.Transform.AffineInverse();
				var bounds = (GlobalTransform * chunk.Transform * chunk.LocalBounds).Grow(-0.1f);

				if (!_live.Any(kv => kv.Value.Intersects(bounds)))
				{
					AddChild(chunk);
					_live[chunk] = bounds;

					var originalRoomIsCorridor = anchorRoom.ChunkData.ChunkType == "corridor";
					var newRoomIsCorridor = chunkData.ChunkType == "corridor";
					GD.Print("Existing room type is corridor:" + originalRoomIsCorridor);
					GD.Print("New room type is corridor:" + newRoomIsCorridor);

					GD.Print("Anchor room data: " + anchorRoom.SceneFilePath);
					GD.Print("New room data: " + chunk.SceneFilePath);

					if (!(originalRoomIsCorridor && newRoomIsCorridor))
					{
						var door = CreateDoor(anchorRoom, anchor);
						door.Room[1] = chunk;
						door.Conn[1] = mine;
					}
					
					RegisterOpen(chunk, except: mine);
					return true;
				}
			}

			chunk.Free(); // never entered the tree, so Free() rather than QueueFree()
		}

		return false;
	}
}
