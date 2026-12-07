using Godot;
using upgradedspoon.globals;

namespace upgradedspoon.world;

public partial class Teleporter : Area3D
{
	[Export] public Marker3D SpawnPoint;
	[Export] public CollisionShape3D CollisionShape;

	private Marker3D _spawnPoint;

	public override void _Ready()
	{
		BodyEntered += OnBodyEntered;
		
		_spawnPoint = GameManager.Instance.ActiveLevel.SpawnPoint;
	}

	private void OnBodyEntered(Node3D body)
	{
		switch (body)
		{
			case RigidBody3D rb:
				rb.Freeze = true;
				rb.GlobalPosition = _spawnPoint.GlobalPosition;
				rb.Freeze = false;
				break;
			case PhysicalBone3D pb:
				var sim = pb.GetParent<PhysicalBoneSimulator3D>();
				sim.PhysicalBonesStopSimulation();
				var root = sim.GetOwner<Node3D>();
				root.GlobalPosition = _spawnPoint.GlobalPosition;
				break;
			default:
				body.GlobalPosition = _spawnPoint.GlobalPosition;
				break;
		}
	}
}
