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
	[Export] public int MaxRooms { get; set; } = 12;
	[Export] public int PlacementTries { get; set; } = 8;
	[Export] public Level Level { get; set; }

	private readonly Dictionary<ChunkBase, Aabb> _live = new();
	private readonly RandomNumberGenerator _rng = new();

	// Connectors that still need something attached.
	private readonly List<(ChunkBase room, Connector conn)> _openConnectors = [];

	// Connectors where growth failed (or the budget ran out). These get capped.
	private readonly List<(ChunkBase room, Connector conn)> _toCap = [];
	
	private IReadOnlyList<ChunkData> _caps;
	private static readonly Transform3D Flip = new(new Basis(Vector3.Up, Mathf.Pi), Vector3.Zero);

	public override void _Ready()
	{
		if (Level == null) return;

		_caps = GameManager.Instance.ChunkRegistry.Caps;
		
		GameManager.Instance.ActiveLevel = Level;
	}

	public void Generate(IReadOnlyList<ChunkData> fixedStart, IReadOnlyList<ChunkData> pool,
		IReadOnlyList<ChunkData> caps, ulong seed)
	{
		_rng.Seed = seed;
		_live.Clear();
		_openConnectors.Clear();
		_toCap.Clear();

		// 1. Fixed start
		var firstData = fixedStart[0];
		var first = firstData.ChunkScene.Instantiate<ChunkBase>();
		first.ChunkData = firstData;
		AddChild(first);
		_live[first] = GlobalTransform * first.Transform * first.LocalBounds;
		RegisterOpen(first, except: null);
		

		// Fixed start if any available.
		foreach (var data in fixedStart.Skip(1))
		{
			if (_openConnectors.Count == 0) break;
			var (room, conn) = _openConnectors[0];
			_openConnectors.RemoveAt(0);
			if (!Link(room, conn, [data], int.MaxValue))
				GD.PushError($"Fixed chunk {data.ResourcePath} didn't fit");
		}

		// 2. Random growth. Stop when we hit MaxRooms or run out of open connectors.
		//    Every open/pending connector will need a cap later, so reserve room for them.
		while (_openConnectors.Count > 0)
		{
			var i = _rng.RandiRange(0, _openConnectors.Count - 1); // use 0 for BFS-ish, Count-1 for long corridors
			var (room, conn) = _openConnectors[i];
			// var data = pool.Where();
			_openConnectors.RemoveAt(i);

			// rooms after placing = live + 1 + reserved caps + (newConnectors) <= MaxRooms
			var reserved = _openConnectors.Count + _toCap.Count;
			var allowedNewOpen = MaxRooms - _live.Count - 1 - reserved;
			
			// GD.Print($"live={_live.Count} open={_openConnectors.Count} toCap={_toCap.Count} allowed={allowedNewOpen} max={MaxRooms} anchor={room.SceneFilePath}");
			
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
		// GD.Print($"final live={_live.Count}");
	}

	private void RegisterOpen(ChunkBase room, Connector except)
	{
		foreach (var c in room.GetConnectors())
		{
			var skip = c == except;
			// GD.Print($"  conn {c.Name} pos={c.GlobalPosition} fwd={-c.GlobalBasis.Z} id={c.GetInstanceId()} except={except?.GetInstanceId()} skip={skip}");
			if (!skip) _openConnectors.Add((room, c));
		}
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
		

		for (var i = 0; i < PlacementTries; i++)
		{
			var chunkData = source[_rng.RandiRange(0, source.Count - 1)];
			var newChunk = chunkData.ChunkScene.Instantiate<ChunkBase>();
			newChunk.ChunkData = chunkData;
			var connectors = newChunk.GetConnectors().ToList();
			var fits = connectors.Where(c => c.Size == anchor.Size).ToList();
			
			
			if (fits.Count > 0 && connectors.Count - 1 <= maxNewOpen)
			{
				var mine = fits[_rng.RandiRange(0, fits.Count - 1)];
				var flip = new Transform3D(new Basis(Vector3.Up, Mathf.Pi), Vector3.Zero);
				newChunk.Transform = anchor.GlobalTransform * flip * mine.Transform.AffineInverse();
				var bounds = (GlobalTransform * newChunk.Transform * newChunk.LocalBounds).Grow(-0.1f);
				// var bounds = (GlobalTransform * newChunk.Transform * newChunk.LocalBounds);

				
				if (!_live.Values.Any(b => b.Intersects(bounds)))
				{
					_live[newChunk] = bounds; // tentative

					if (LeavesAreCappable(newChunk, mine))
					{
						AddChild(newChunk);

						var originalRoomIsCorridor = anchorRoom.ChunkData.ChunkType == "corridor";
						var newRoomIsCorridor = chunkData.ChunkType == "corridor";
						if (!(originalRoomIsCorridor && newRoomIsCorridor))
						{
							var door = CreateDoor(anchorRoom, anchor);
							door.Room[1] = newChunk;
							door.Conn[1] = mine;
						}

						RegisterOpen(newChunk, except: mine);
						return true;
					}

					// GD.Print("Not cappable");

					_live.Remove(newChunk); // rejected, fall through to Free() below
				}
			}

			newChunk.Free(); // never entered the tree, so Free() rather than QueueFree()
		}

		return false;
	}
	
	/// True if every connector the new chunk adds (other than the one we attach through)
	/// could still be sealed by some cap given the current layout.
	private bool LeavesAreCappable(ChunkBase newChunk, Connector mine)
	{
		foreach (var c in newChunk.GetConnectors())
		{
			if (c.GetInstanceId() == mine.GetInstanceId()) continue;

			// Same math Link uses, so newChunk need not be in the tree yet.
			var worldAnchor = GlobalTransform * newChunk.Transform * c.Transform;
			if (!CanAttachAny(c, worldAnchor, _caps)) return false;
		}
		return true;
	}

	private bool CanAttachAny(Connector anchor, Transform3D worldAnchor, IReadOnlyList<ChunkData> source)
	{
		// GD.Print(source);
		if (source == null) return false;

		foreach (var data in source) // try all of them, not random, so a "no" is a real no
		{
			var probe = data.ChunkScene.Instantiate<ChunkBase>();
			// GD.Print(probe.SceneFilePath);
			try
			{
				foreach (var c in probe.GetConnectors().Where(c => c.Size == anchor.Size))
				{
					var xf = worldAnchor * Flip * c.Transform.AffineInverse();
					var bounds = (GlobalTransform * xf * probe.LocalBounds).Grow(-0.1f);
					if (!_live.Values.Any(b => b.Intersects(bounds))) return true;
				}
			}
			finally
			{
				probe.Free(); // never entered the tree
			}
		}

		return false;
	}
}
