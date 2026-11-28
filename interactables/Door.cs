using System;
using Godot;
using Godot.Collections;
using upgradedspoon.chunks;
using upgradedspoon.globals;
using upgradedspoon.player.controller;
using upgradedspoon.player.interaction;
using upgradedspoon.traits;
using Interactable = upgradedspoon.traits.interactable.Interactable;

namespace upgradedspoon.interactables;

public partial class Door : Interactable
{
    [Export] public Node3D SwingPivot;
    [Export] public float OpenAngleDegrees = 90f;
    [Export] public float Duration = 0.5f;
    [Export] public Connector ConnectionPoint;
    [Export] public Area3D TriggerArea;
    
    public ChunkBase[] Room = new ChunkBase[2];  // the room on each side (null until filled)
    public Connector[] Conn = new Connector[2];  // the connector on each side
    public void Lock() { /*  */ }

    public event EventHandler Opening;
    public event EventHandler<DoorCrossedArgs> Crossed;

    private PlayerController _player;
    private bool _side; // Which side the player's on. 0 = room left 1 == room entering
    
    private bool _opened;
    private float _closedY;
    private Tween _tween;
    private bool _transitioning;

    public override void _Ready()
    {
        base._Ready();
        SetProcess(false);
        _closedY = SwingPivot.Rotation.Y;

        TriggerArea.BodyEntered += body =>
        {
            if (body is not PlayerController playerController) return;
            _player = playerController;
            _side = SideOf(_player);
            SetProcess(true);
        };

        TriggerArea.BodyExited += body =>
        {
            if (body != _player) return;
            _player = null;
            SetProcess(false);
        };
    }

    public override void _Process(double delta)
    {
        var d = SignedDifference(_player);
        var side = d > 0;
        if (side == _side || Mathf.Abs(d) < 0.5f) return;

        var from = Room[_side ? 1 : 0];
        var to = Room[side ? 1 : 0];
        DoorCrossedArgs args = new(from, to);

        Crossed?.Invoke(this, args);
        _side = side;
    }

    private bool SideOf(PlayerController player)
    {
        return SignedDifference(player) > 0 ;
    }

    private float SignedDifference(Node3D player)
    {
        return GlobalBasis.Z.Dot(player.GlobalPosition - GlobalPosition);
    }

    public override void Interact(Interactor interactor, Dictionary msg = null)
    {
        if (_transitioning) return;
        _transitioning = true;
        
        _opened = !_opened;
        Action = _opened ? "Shut" : "Open";
        Opening?.Invoke(this, EventArgs.Empty);
        DoorCrossedArgs args = new (Room[0], Room[1]);
        Crossed?.Invoke(this, args);
        // SignalBus.Instance.RaiseInteractableSeen(this);

        var target = _closedY + (_opened ? Mathf.DegToRad(OpenAngleDegrees) : 0f);

        _tween?.Kill(); // interrupt mid-swing so spamming interact doesn't stack tweens
        _tween = CreateTween();
        _tween.SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        _tween.TweenProperty(SwingPivot, "rotation:y", target, Duration);
        _tween.TweenCallback(Callable.From(() => _transitioning = false));
    }
}

public class DoorCrossedArgs(ChunkBase from, ChunkBase to) : EventArgs
{
    public ChunkBase From { get; private set; } = from;
    public ChunkBase To { get; private set; } = to;
}