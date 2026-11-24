"""Builds the wall repair gun in Blender (run headless):
  Blender -b --python build_repair_gun.py -- <out_dir>
Reference: the Tripo model in ../tripo-output (proportions measured from its side and front views).
Axes while modelling: +Y muzzle, +Z up, +X the gun's right. Units: metres.
Objects exported: Body (everything static), Glow (muzzle light), NeedleL / NeedleR (origin at the dial centre),
AntennaBall. One material: every face's UV points at its colour in a 4x2 palette image.
"""
import bpy, bmesh, sys, os, math
from mathutils import Vector, Matrix

out_dir = sys.argv[sys.argv.index("--") + 1]
bpy.ops.wm.read_factory_settings(use_empty=True)

PALETTE = [  # name, sRGB hex
    ("cream", 0xE6D8C0), ("slate", 0x5A6072), ("wood", 0xD9853F), ("red", 0xE0392B),
    ("dial", 0xF6EBCB), ("ink", 0x34384A), ("slate_dark", 0x454A5B), ("cream_shade", 0xD3C4AA),
]
IDX = {n: i for i, (n, _) in enumerate(PALETTE)}
mats = []
for n, _ in PALETTE:
    mats.append(bpy.data.materials.new(n))

parts = []  # objects to join into Body


def obj_from_bm(bm, name, color):
    me = bpy.data.meshes.new(name)
    bm.normal_update()
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    me.materials.append(mats[IDX[color]])
    return ob


def bevel_all(bm, width, segs=2, edges=None):
    if width <= 0:
        return
    es = edges if edges is not None else bm.edges[:]
    bmesh.ops.bevel(bm, geom=es, offset=width, segments=segs, profile=0.5, affect='EDGES', clamp_overlap=True)


def box(name, size, loc, color, bevel=0.0, segs=2, rot=None, taper_front=None, add=True, taper_rear=None):
    """size = (x, y, z). taper_front scales the +Y end face in x and z."""
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=Vector(size), verts=bm.verts)
    if taper_front:
        for v in bm.verts:
            if v.co.y > 0:
                v.co.x *= taper_front[0]
                v.co.z *= taper_front[1]
    if taper_rear:
        for v in bm.verts:
            if v.co.y < 0:
                v.co.x *= taper_rear[0]
                v.co.z *= taper_rear[1]
    bevel_all(bm, bevel, segs)
    m = Matrix.Translation(Vector(loc))
    if rot:
        m = m @ rot
    bmesh.ops.transform(bm, matrix=m, verts=bm.verts)
    ob = obj_from_bm(bm, name, color)
    if add:
        parts.append(ob)
    return ob


def prism(name, profile, width, color, bevel=0.0, segs=2, add=True):
    """profile: list of (y, z) points, counter-clockwise seen from +X. Extruded across X."""
    bm = bmesh.new()
    vs = [bm.verts.new((-width / 2, y, z)) for y, z in profile]
    f = bm.faces.new(vs)
    r = bmesh.ops.extrude_face_region(bm, geom=[f])
    bmesh.ops.translate(bm, vec=(width, 0, 0), verts=[e for e in r["geom"] if isinstance(e, bmesh.types.BMVert)])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bevel_all(bm, bevel, segs)
    ob = obj_from_bm(bm, name, color)
    if add:
        parts.append(ob)
    return ob


def cyl(name, r1, r2, depth, loc, axis, color, segs=20, bevel=0.0, bsegs=2, add=True, cap_bevel_only=True):
    """Cylinder / cone frustum whose axis points along `axis` (r1 at the start, r2 at the end)."""
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=segs, radius1=r1, radius2=r2, depth=depth)
    if bevel > 0:
        es = [e for e in bm.edges if abs(e.verts[0].co.z - e.verts[1].co.z) < 1e-6] if cap_bevel_only else bm.edges[:]
        bevel_all(bm, bevel, bsegs, es)
    rot = Vector((0, 0, 1)).rotation_difference(Vector(axis).normalized()).to_matrix().to_4x4()
    bmesh.ops.transform(bm, matrix=Matrix.Translation(Vector(loc)) @ rot, verts=bm.verts)
    ob = obj_from_bm(bm, name, color)
    if add:
        parts.append(ob)
    return ob


def cut(target, cutter):
    """target = target minus cutter; the cutter is removed. Faces made by the cut keep the cutter's material."""
    for m in cutter.data.materials:
        if m.name not in [x.name for x in target.data.materials]:
            target.data.materials.append(m)
    mod = target.modifiers.new("cut", "BOOLEAN")
    mod.operation = "DIFFERENCE"
    mod.object = cutter
    mod.solver = "EXACT"
    mod.material_mode = "TRANSFER"
    bpy.ops.object.select_all(action="DESELECT")
    target.select_set(True)
    bpy.context.view_layer.objects.active = target
    bpy.ops.object.modifier_apply(modifier=mod.name)
    bpy.data.objects.remove(cutter)


RX = lambda deg: Matrix.Rotation(math.radians(deg), 4, "X")

# ------------------------------------------------------------------ body
BODY_W, BODY_H = 0.104, 0.070
ZC = BODY_H / 2                      # centre line of the body
# one block from the bumper to the hood; the back end narrows into the bumper
box("Body", (BODY_W, 0.166, BODY_H), (0, -0.005, ZC), "cream", bevel=0.017, segs=3, taper_rear=(0.90, 0.90))
# rear cap: rounded dark bumper, with a lighter inset plate and a small round service cap
box("RearCap", (0.100, 0.036, 0.068), (0, -0.104, ZC), "slate", bevel=0.018, segs=3, taper_rear=(0.82, 0.82))
box("RearPlate", (0.050, 0.006, 0.030), (0, -0.1205, ZC), "slate_dark", bevel=0.006, segs=2)
# collar where the body meets the bumper, and one where the neck meets the hood
box("CollarFront", (0.108, 0.006, 0.073), (0, 0.0735, ZC), "slate_dark", bevel=0.003, segs=1)

# ------------------------------------------------------------------ hood (muzzle)
HOOD_W, HOOD_H, HOOD_Y0, HOOD_Y1 = 0.113, 0.073, 0.075, 0.122
WIN_W, WIN_H = 0.084, 0.030
hood = box("Hood", (HOOD_W, HOOD_Y1 - HOOD_Y0, HOOD_H), (0, (HOOD_Y0 + HOOD_Y1) / 2, ZC), "slate",
           bevel=0.013, segs=3, taper_front=(1.04, 1.04), add=False)
cutter = box("HoodCut", (WIN_W, 0.030, WIN_H), (0, HOOD_Y1 + 0.015 - 0.014, ZC), "slate_dark", bevel=0.006, segs=2, add=False)
cut(hood, cutter)
parts.append(hood)
MUZZLE_Y = HOOD_Y1 - 0.0125          # the glowing face sits at the bottom of the recess

# ------------------------------------------------------------------ dials, one per side
DIAL_Y, DIAL_Z, DIAL_R, FACE_R = -0.043, ZC + 0.001, 0.0345, 0.0265
DIAL_X0, DIAL_X1 = 0.040, 0.0715     # the housing runs from inside the body to its outer rim
FULL, EMPTY = 58.0, -58.0            # needle angle in degrees from straight up, positive toward the muzzle
for s in (1, -1):
    tag = "R" if s > 0 else "L"
    rim = cyl("DialRim" + tag, DIAL_R, DIAL_R, DIAL_X1 - DIAL_X0, (s * (DIAL_X0 + DIAL_X1) / 2, DIAL_Y, DIAL_Z), (s, 0, 0),
              "slate", segs=24, bevel=0.005, bsegs=2, add=False)
    c = cyl("DialCut" + tag, FACE_R, FACE_R, 0.02, (s * (DIAL_X1 + 0.010 - 0.006), DIAL_Y, DIAL_Z), (s, 0, 0), "dial", segs=24, add=False)
    cut(rim, c)
    parts.append(rim)
    face_x = DIAL_X1 - 0.006
    # tick marks; the last one at the empty end is a wider red block
    for i in range(5):
        a = math.radians(EMPTY + (FULL - EMPTY) * i / 4)
        d = Vector((0, math.sin(a), math.cos(a)))
        low = i == 0
        box(f"Tick{tag}{i}", (0.0016, 0.0058 if low else 0.0026, 0.0068), (s * (face_x + 0.0006), DIAL_Y + d.y * (FACE_R - 0.0062), DIAL_Z + d.z * (FACE_R - 0.0062)),
            "red" if low else "ink", rot=RX(-math.degrees(a)))
    # two small screws on the rim
    for a in (135, 225):
        r = math.radians(a)
        cyl(f"Screw{tag}{a}", 0.0026, 0.0026, 0.002, (s * (DIAL_X1 + 0.0004), DIAL_Y + math.sin(r) * (DIAL_R - 0.0042), DIAL_Z + math.cos(r) * (DIAL_R - 0.0042)),
            (s, 0, 0), "slate_dark", segs=8)
    # side vent: a dark plate with three slots
    box("Vent" + tag, (0.008, 0.046, 0.022), (s * (BODY_W / 2 - 0.0005), 0.026, ZC), "slate", bevel=0.0035, segs=2)
    for k in range(3):
        box(f"Slot{tag}{k}", (0.002, 0.007, 0.012), (s * (BODY_W / 2 + 0.0034), 0.012 + k * 0.014, ZC), "ink")

# ------------------------------------------------------------------ antenna (ball is its own object)
ANT = Vector((0, -0.074, BODY_H))
cyl("AntBase", 0.0165, 0.0115, 0.012, ANT + Vector((0, 0, 0.004)), (0, 0, 1), "slate", segs=12, bevel=0.002, bsegs=1)
lean = RX(16)                       # tips backwards
adir = (lean @ Vector((0, 0, 1, 0))).xyz
cyl("AntStalk", 0.0068, 0.0046, 0.036, ANT + Vector((0, 0, 0.008)) + adir * 0.018, adir, "cream", segs=10)
ANT_TIP = ANT + Vector((0, 0, 0.008)) + adir * 0.046

# ------------------------------------------------------------------ grip
GRIP_W = 0.052
grip_profile = [(-0.004, 0.012), (-0.096, 0.012), (-0.110, -0.106), (-0.030, -0.106)]
prism("Grip", grip_profile, GRIP_W, "cream", bevel=0.011, segs=3)
# wood panels: a band down each side, standing a little proud of the shell
wood_profile = [(-0.026, -0.006), (-0.080, -0.006), (-0.093, -0.106), (-0.048, -0.106)]
prism("GripWood", wood_profile, GRIP_W + 0.005, "wood", bevel=0.0035, segs=2)
# fillet block that blends the grip into the body
box("GripNeck", (0.066, 0.096, 0.020), (0, -0.050, 0.006), "cream", bevel=0.008, segs=2)
# foot
box("Foot", (0.074, 0.094, 0.026), (0, -0.071, -0.117), "slate", bevel=0.009, segs=3)
box("FootBand", (0.068, 0.088, 0.004), (0, -0.071, -0.1035), "slate_dark", bevel=0.0015, segs=1)

# ------------------------------------------------------------------ trigger: a hooked red lever
trig = [(0.030, 0.006), (0.004, 0.006), (0.002, -0.020), (0.006, -0.040), (0.018, -0.042), (0.021, -0.026), (0.034, -0.016)]
# its own object so it can swing when the player pulls the real trigger; origin = hinge, up inside the body
TRIG_PIVOT = Vector((0, 0.024, 0.004))
trigger = prism("Trigger", [(y - TRIG_PIVOT.y, z - TRIG_PIVOT.z) for y, z in trig], 0.017, "red", bevel=0.0035, segs=2, add=False)
trigger.location = TRIG_PIVOT
box("TriggerSlot", (0.024, 0.040, 0.006), (0, 0.016, 0.0015), "slate_dark", bevel=0.002, segs=1)

# ------------------------------------------------------------------ join the static parts
bpy.ops.object.select_all(action="DESELECT")
for o in parts:
    o.select_set(True)
bpy.context.view_layer.objects.active = parts[0]
bpy.ops.object.join()
body = bpy.context.view_layer.objects.active
body.name = "Body"

# ------------------------------------------------------------------ moving / glowing parts
glow_bm = bmesh.new()
g = [glow_bm.verts.new(p) for p in ((-WIN_W / 2 + 0.002, MUZZLE_Y, ZC - WIN_H / 2 + 0.002), (WIN_W / 2 - 0.002, MUZZLE_Y, ZC - WIN_H / 2 + 0.002),
                                    (WIN_W / 2 - 0.002, MUZZLE_Y, ZC + WIN_H / 2 - 0.002), (-WIN_W / 2 + 0.002, MUZZLE_Y, ZC + WIN_H / 2 - 0.002))]
glow_bm.faces.new(g)
bmesh.ops.recalc_face_normals(glow_bm, faces=glow_bm.faces)
glow = obj_from_bm(glow_bm, "Glow", "dial")
if glow.data.polygons[0].normal.y < 0:
    glow.data.flip_normals()

needles = []
for s in (1, -1):
    tag = "R" if s > 0 else "L"
    x = s * (DIAL_X1 - 0.006 + 0.0022) - s * (DIAL_X1 - 0.006)   # offset from the dial face, in the needle's own space
    n = prism("NeedleBlade", [(0.0030, 0.0), (-0.0030, 0.0), (-0.0008, 0.0215), (0.0008, 0.0215)], 0.0016, "red", add=False)
    hub = cyl("NeedleHub", 0.0052, 0.0044, 0.0046, (0, 0, 0), (s, 0, 0), "slate", segs=10, add=False)
    for v in n.data.vertices:
        v.co.x += x
    for v in hub.data.vertices:
        v.co.x += x + s * 0.0012
    bpy.ops.object.select_all(action="DESELECT")
    n.select_set(True); hub.select_set(True)
    bpy.context.view_layer.objects.active = n
    bpy.ops.object.join()
    n.name = "Needle" + tag
    n.location = (s * (DIAL_X1 - 0.006), DIAL_Y, DIAL_Z)
    needles.append(n)

ball_bm = bmesh.new()
bmesh.ops.create_icosphere(ball_bm, subdivisions=2, radius=0.0142)
ball = obj_from_bm(ball_bm, "AntennaBall", "red")
ball.location = ANT_TIP

# ------------------------------------------------------------------ one material: UVs into a palette image
COLS, ROWS = 4, 2
img = bpy.data.images.new("RepairGunPalette", COLS * 8, ROWS * 8, alpha=False)
px = [0.0] * (COLS * 8 * ROWS * 8 * 4)
def srgb_to_lin(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4
for i, (_, hexv) in enumerate(PALETTE):
    r, g_, b = ((hexv >> 16) & 255) / 255, ((hexv >> 8) & 255) / 255, (hexv & 255) / 255
    cx, cy = i % COLS, i // COLS
    for yy in range(8):
        for xx in range(8):
            k = ((cy * 8 + yy) * COLS * 8 + cx * 8 + xx) * 4
            px[k:k + 4] = [r, g_, b, 1.0]
img.pixels = px
img.filepath_raw = os.path.join(out_dir, "RepairGunPalette.png")
img.file_format = "PNG"
img.save()

single = bpy.data.materials.new("RepairGun")
total_tris = 0
for ob in [body, glow, ball, trigger] + needles:
    me = ob.data
    uv = me.uv_layers.new(name="UVMap")
    names = [m.name for m in me.materials]
    for poly in me.polygons:
        i = IDX[names[poly.material_index]]
        u, v = (i % COLS + 0.5) / COLS, (i // COLS + 0.5) / ROWS
        for li in poly.loop_indices:
            uv.data[li].uv = (u, v)
        poly.use_smooth = False
        poly.material_index = 0
        total_tris += len(poly.vertices) - 2
    me.materials.clear()
    me.materials.append(single)
    print("object", ob.name, "tris", sum(len(p.vertices) - 2 for p in me.polygons), "loc", tuple(round(c, 4) for c in ob.location))

bb = [body.matrix_world @ Vector(c) for c in body.bound_box]
print("body bounds x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f" % (min(v.x for v in bb), max(v.x for v in bb), min(v.y for v in bb),
                                                               max(v.y for v in bb), min(v.z for v in bb), max(v.z for v in bb)))
print("muzzle", (0, round(MUZZLE_Y, 4), round(ZC, 4)), "window", WIN_W, WIN_H, "antenna tip", tuple(round(c, 4) for c in ANT_TIP), "total tris", total_tris)

bpy.ops.object.select_all(action="SELECT")
bpy.ops.export_scene.fbx(filepath=os.path.join(out_dir, "RepairGunModel.fbx"), use_selection=True, apply_scale_options="FBX_SCALE_ALL",
                         axis_forward="-Z", axis_up="Y", bake_space_transform=True, mesh_smooth_type="FACE", path_mode="STRIP")
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(os.path.dirname(os.path.abspath(__file__)), "repair_gun.blend"))
print("exported")
