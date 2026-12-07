extends Node3D

@export var initial_anim: StringName

func _ready() -> void:
	$AnimationPlayer.current_animation = initial_anim
