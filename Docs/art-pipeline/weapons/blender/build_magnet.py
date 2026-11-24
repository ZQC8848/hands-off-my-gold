"""Builds the coin magnet in Blender (run headless):
  Blender -b --python build_magnet.py -- <out_dir> [preview.png]
Reference: ../coin-magnet/magnet-a2-nohandle.png (red horseshoe, gold pole tips with a coin on each end face, no handle).
Style: faceted, flat colours. One material: every face's UV points at its colour in CoinMagnetPalette.png.
Units: metres, Z up. The U lies in the YZ plane: arms at z = +-ARM, poles point to -Y, the bend is on the +Y side,
origin at the centre of the bend. Unity import maps Blender (x, y, z) to (-x, z, -y): poles forward (+z), arms one above
the other, so the hand wraps the bend like a handle.
"""
import bpy, bmesh, sys, os, math
from mathutils import Vector, Matrix

args = sys.argv[sys.argv.index("--") + 1:]
out_dir = args[0]
preview = args[1] if len(args) > 1 else None

PALETTE = [("red", 0xD9261F), ("gold", 0xF7B500), ("gold_light", 0xFFD21F), ("gold_dark", 0xD99A00)]
IDX = {n: i for i, (n, _) in enumerate(PALETTE)}

ARM = 0.070          # centre line of an arm above / below the middle
BAR = 0.037          # radius of the red bar (8 sides)
RED_ARM = 0.070      # straight red part of each arm
TIP = 0.055          # gold pole tip
TIP_R = 0.044        # its radius (6 sides)
BEND_STEPS = 6

bpy.ops.wm.read_factory_settings(use_empty=True)
mats = {}
for n, h in PALETTE:
    m = bpy.data.materials.new(n)
    m.diffuse_color = (((h >> 16) & 255) / 255, ((h >> 8) & 255) / 255, (h & 255) / 255, 1.0)
    mats[n] = m


def add(bm, name, color):
    me = bpy.data.meshes.new(name)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    me.materials.append(mats[color])
    return ob


def prism(name, radius, depth, y_front, z, color, sides, bevel=0.0):
    """A prism along Y whose front (pole side) face is at y_front and which runs back towards +Y."""
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, segments=sides, radius1=radius, radius2=radius, depth=depth)
    if bevel > 0:
        bmesh.ops.bevel(bm, geom=bm.edges[:], offset=bevel, segments=1, profile=0.5, affect='EDGES', clamp_overlap=True)
    m = Matrix.Translation(Vector((0, y_front + depth * 0.5, z))) @ Matrix.Rotation(math.radians(90), 4, "X") \
        @ Matrix.Rotation(math.radians(180 / sides), 4, "Z")
    bmesh.ops.transform(bm, matrix=m, verts=bm.verts)
    return add(bm, name, color)


# ---- the red U: an octagon swept along top arm -> bend -> bottom arm
path = [(Vector((0, -RED_ARM, ARM)), Vector((0, 1, 0)))]
for i in range(BEND_STEPS + 1):
    a = math.pi * i / BEND_STEPS
    path.append((Vector((0, ARM * math.sin(a), ARM * math.cos(a))), Vector((0, math.cos(a), -math.sin(a)))))
path.append((Vector((0, -RED_ARM, -ARM)), Vector((0, -1, 0))))
bm = bmesh.new()
X = Vector((1, 0, 0))
rings = []
for p, t in path:
    n = t.cross(X).normalized()
    rings.append([bm.verts.new(p + BAR * (math.cos(k * math.pi / 4 + math.pi / 8) * X + math.sin(k * math.pi / 4 + math.pi / 8) * n))
                  for k in range(8)])
for a, b in zip(rings, rings[1:]):
    for i in range(8):
        j = (i + 1) % 8
        bm.faces.new((a[i], a[j], b[j], b[i]))
bm.faces.new(rings[0])
bm.faces.new(rings[-1])
parts = [add(bm, "U", "red")]

# ---- the gold pole tips, each with a coin on the end face
for z in (ARM, -ARM):
    y0 = -RED_ARM - TIP
    parts.append(prism("Tip", TIP_R, TIP + 0.006, y0, z, "gold", 6, bevel=0.007))
    parts.append(prism("CoinRim", 0.029, 0.010, y0 - 0.005, z, "gold_light", 10, bevel=0.0015))
    parts.append(prism("CoinFace", 0.021, 0.010, y0 - 0.0075, z, "gold_dark", 10, bevel=0.0015))

bpy.ops.object.select_all(action="DESELECT")
for o in parts:
    o.select_set(True)
bpy.context.view_layer.objects.active = parts[0]
bpy.ops.object.join()
ob = bpy.context.view_layer.objects.active
ob.name = "CoinMagnet"
for poly in ob.data.polygons:
    poly.use_smooth = False

# ---- preview render (per-colour materials, before they are merged into the palette material)
if preview:
    sc = bpy.context.scene
    cam = bpy.data.objects.new("Cam", bpy.data.cameras.new("Cam"))
    sc.collection.objects.link(cam)
    cam.location = Vector((0.30, -0.36, 0.16))
    cam.rotation_euler = (Vector((0, -0.02, 0)) - cam.location).to_track_quat("-Z", "Y").to_euler()
    cam.data.lens = 60
    sc.camera = cam
    sc.render.engine = "BLENDER_WORKBENCH"
    sc.display.shading.light = "STUDIO"
    sc.display.shading.color_type = "MATERIAL"
    sc.display.shading.show_cavity = True
    sc.render.resolution_x = sc.render.resolution_y = 900
    sc.render.film_transparent = False
    sc.view_settings.view_transform = "Standard"
    sc.display.shading.studio_light = "paint.sl"
    if sc.world is None:
        sc.world = bpy.data.worlds.new("W")
    sc.world.color = (1, 1, 1)
    sc.display.shading.background_type = "WORLD"
    sc.render.filepath = preview
    bpy.ops.render.render(write_still=True)
    bpy.data.objects.remove(cam)

# ---- palette texture, palette UVs, one material
cols = len(PALETTE)
img = bpy.data.images.new("CoinMagnetPalette", cols * 8, 8, alpha=False)
px = [0.0] * (cols * 8 * 8 * 4)
for i, (_, h) in enumerate(PALETTE):
    r, g, b = ((h >> 16) & 255) / 255, ((h >> 8) & 255) / 255, (h & 255) / 255
    for yy in range(8):
        for xx in range(8):
            k = (yy * cols * 8 + i * 8 + xx) * 4
            px[k:k + 4] = [r, g, b, 1.0]
img.pixels = px
img.filepath_raw = os.path.join(out_dir, "CoinMagnetPalette.png")
img.file_format = "PNG"
img.save()
me = ob.data
uv = me.uv_layers.new(name="UVMap")
names = [m.name for m in me.materials]
for poly in me.polygons:
    i = IDX[names[poly.material_index]]
    for li in poly.loop_indices:
        uv.data[li].uv = ((i + 0.5) / cols, 0.5)
    poly.material_index = 0
me.materials.clear()
me.materials.append(bpy.data.materials.new("CoinMagnet"))
lo = [min(v.co[k] for v in me.vertices) for k in range(3)]
hi = [max(v.co[k] for v in me.vertices) for k in range(3)]
print("CoinMagnet tris", sum(len(p.vertices) - 2 for p in me.polygons), "size", [round(hi[k] - lo[k], 3) for k in range(3)],
      "y", round(lo[1], 3), round(hi[1], 3))
bpy.ops.object.select_all(action="SELECT")
bpy.ops.export_scene.fbx(filepath=os.path.join(out_dir, "CoinMagnet.fbx"), use_selection=True, apply_scale_options="FBX_SCALE_ALL",
                         axis_forward="-Z", axis_up="Y", bake_space_transform=True, mesh_smooth_type="FACE", path_mode="STRIP")
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(os.path.dirname(os.path.abspath(__file__)), "CoinMagnet.blend"))
