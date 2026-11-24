"""Builds the three new weapons in Blender (run headless):
  Blender -b --python build_weapons.py -- <out_dir> [hammer|bow|visor ...]
References (the Codex concept sheets, measured in pixels and scaled to the real size):
  ../stone-hammer/stone-hammer-v4.png, ../thunder-bow/thunder-bow-v3b.png, ../laser-visor/laser-visor-v3.png
Style: single-step chamfers (faceted), flat colours. One shared material: every face's UV points at its colour in
WeaponsPalette.png. Parts that glow or move are separate objects (names starting with Glow / Lens / Crystal glow).
Units: metres, Z up.
"""
import bpy, bmesh, sys, os, math
from mathutils import Vector, Matrix

args = sys.argv[sys.argv.index("--") + 1:]
out_dir = args[0]
which = args[1:] or ["hammer", "bow", "visor"]

PALETTE = [
    ("stone", 0xB7B1AE), ("stone_dark", 0x98938F), ("slate", 0x5F636E), ("slate_dark", 0x494D58),
    ("wood", 0xC9762F), ("wood_dark", 0xA9602A), ("cream", 0xEAD7B8), ("copper", 0xD9824A),
    ("amber", 0xFFB81F), ("amber_core", 0xFFD65C), ("violet", 0xB45CFF), ("violet_core", 0xDDB0FF),
    ("magenta", 0xFF1FD0), ("ink", 0x2E313A), ("crack", 0x6E6964), ("white", 0xFFFFFF),
]
IDX = {n: i for i, (n, _) in enumerate(PALETTE)}
COLS, ROWS = 4, 4
mats = {}


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    mats.clear()
    for n, _ in PALETTE:
        mats[n] = bpy.data.materials.new(n)


def obj_from_bm(bm, name, color):
    me = bpy.data.meshes.new(name)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    me.materials.append(mats[color])
    return ob


def bevel_all(bm, width, segs=1, edges=None):
    if width > 0:
        bmesh.ops.bevel(bm, geom=edges if edges is not None else bm.edges[:], offset=width, segments=segs, profile=0.5,
                        affect='EDGES', clamp_overlap=True)


def box(name, size, loc, color, bevel=0.0, segs=1, rot=None, taper_y=None, taper_ny=None):
    """size (x, y, z). taper_y / taper_ny scale the +Y / -Y end in (x, z)."""
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=Vector(size), verts=bm.verts)
    for v in bm.verts:
        t = taper_y if v.co.y > 0 else taper_ny
        if t:
            v.co.x *= t[0]
            v.co.z *= t[1]
    bevel_all(bm, bevel, segs)
    m = Matrix.Translation(Vector(loc))
    if rot:
        m = m @ rot
    bmesh.ops.transform(bm, matrix=m, verts=bm.verts)
    return obj_from_bm(bm, name, color)


def extrude_poly(name, pts, depth, color, plane="YZ", bevel=0.0, segs=1):
    """A flat polygon extruded symmetrically by `depth`. plane "YZ": pts are (y, z), extruded along X.
    plane "XZ": pts are (x, z), extruded along Y."""
    bm = bmesh.new()
    if plane == "YZ":
        vs = [bm.verts.new((-depth / 2, a, b)) for a, b in pts]
        vec = (depth, 0, 0)
    else:
        vs = [bm.verts.new((a, -depth / 2, b)) for a, b in pts]
        vec = (0, depth, 0)
    f = bm.faces.new(vs)
    r = bmesh.ops.extrude_face_region(bm, geom=[f])
    bmesh.ops.translate(bm, vec=vec, verts=[e for e in r["geom"] if isinstance(e, bmesh.types.BMVert)])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bevel_all(bm, bevel, segs)
    return obj_from_bm(bm, name, color)


def cyl(name, r1, r2, depth, loc, axis, color, segs=8, bevel=0.0, phase=None):
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=segs, radius1=r1, radius2=r2, depth=depth)
    if phase is None:
        phase = math.pi / segs      # flat side forward, like the reference
    bmesh.ops.rotate(bm, cent=(0, 0, 0), matrix=Matrix.Rotation(phase, 3, "Z"), verts=bm.verts)
    if bevel > 0:
        bevel_all(bm, bevel, 1, [e for e in bm.edges if abs(e.verts[0].co.z - e.verts[1].co.z) < 1e-6])
    rot = Vector((0, 0, 1)).rotation_difference(Vector(axis).normalized()).to_matrix().to_4x4()
    bmesh.ops.transform(bm, matrix=Matrix.Translation(Vector(loc)) @ rot, verts=bm.verts)
    return obj_from_bm(bm, name, color)


def gem(name, radius, scale, loc, color, subdiv=1, rot=None):
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=subdiv, radius=radius)
    bmesh.ops.scale(bm, vec=Vector(scale), verts=bm.verts)
    m = Matrix.Translation(Vector(loc))
    if rot:
        m = m @ rot
    bmesh.ops.transform(bm, matrix=m, verts=bm.verts)
    return obj_from_bm(bm, name, color)


def loft(name, rings, color, bevel=0.0):
    """rings: list of 4-corner loops (same order). Consecutive loops are bridged; both ends capped."""
    bm = bmesh.new()
    loops = [[bm.verts.new(p) for p in ring] for ring in rings]
    n = len(loops[0])
    for a, b in zip(loops, loops[1:]):
        for i in range(n):
            j = (i + 1) % n
            bm.faces.new((a[i], a[j], b[j], b[i]))
    bm.faces.new(loops[0])
    bm.faces.new(loops[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bevel_all(bm, bevel, 1)
    return obj_from_bm(bm, name, color)


def cut(target, cutter):
    for m in cutter.data.materials:
        if m.name not in [x.name for x in target.data.materials]:
            target.data.materials.append(m)
    mod = target.modifiers.new("cut", "BOOLEAN")
    mod.operation, mod.object, mod.solver, mod.material_mode = "DIFFERENCE", cutter, "EXACT", "TRANSFER"
    bpy.ops.object.select_all(action="DESELECT")
    target.select_set(True)
    bpy.context.view_layer.objects.active = target
    bpy.ops.object.modifier_apply(modifier=mod.name)
    bpy.data.objects.remove(cutter)


def join(name, objs, origin=None):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    if len(objs) > 1:
        bpy.ops.object.join()
    ob = bpy.context.view_layer.objects.active
    ob.name = name
    if origin is not None:
        o = Vector(origin)
        ob.data.transform(Matrix.Translation(-o))
        ob.location = o
    return ob


def shift_all(offset):
    for ob in bpy.data.objects:
        ob.location = ob.location + Vector(offset)


RX = lambda d: Matrix.Rotation(math.radians(d), 4, "X")
RY = lambda d: Matrix.Rotation(math.radians(d), 4, "Y")
RZ = lambda d: Matrix.Rotation(math.radians(d), 4, "Z")


def finish(file_name):
    """Palette UVs, one material, export FBX, save the .blend."""
    img = bpy.data.images.new("WeaponsPalette", COLS * 8, ROWS * 8, alpha=False)
    px = [0.0] * (COLS * 8 * ROWS * 8 * 4)
    for i, (_, h) in enumerate(PALETTE):
        r, g, b = ((h >> 16) & 255) / 255, ((h >> 8) & 255) / 255, (h & 255) / 255
        cx, cy = i % COLS, i // COLS
        for yy in range(8):
            for xx in range(8):
                k = ((cy * 8 + yy) * COLS * 8 + cx * 8 + xx) * 4
                px[k:k + 4] = [r, g, b, 1.0]   # 8-bit sRGB image: stored as-is
    img.pixels = px
    img.filepath_raw = os.path.join(out_dir, "WeaponsPalette.png")
    img.file_format = "PNG"
    img.save()
    single = bpy.data.materials.new("Weapons")
    total = 0
    for ob in [o for o in bpy.data.objects if o.type == "MESH"]:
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
            total += len(poly.vertices) - 2
        me.materials.clear()
        me.materials.append(single)
        print("  object", ob.name, "tris", sum(len(p.vertices) - 2 for p in me.polygons), "origin", tuple(round(c, 4) for c in ob.location))
    print(file_name, "total tris", total)
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.export_scene.fbx(filepath=os.path.join(out_dir, file_name + ".fbx"), use_selection=True, apply_scale_options="FBX_SCALE_ALL",
                             axis_forward="-Z", axis_up="Y", bake_space_transform=True, mesh_smooth_type="FACE", path_mode="STRIP")
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(os.path.dirname(os.path.abspath(__file__)), file_name + ".blend"))


# ====================================================================== stone hammer
def build_hammer():
    """Total length 0.65 m. Head long axis = Y (flat striking face at -Y, blunt wedge at +Y), handle along -Z.
    Built with the head centre at the origin, then shifted so the origin is the hold point on the handle."""
    reset()
    HX, HZ = 0.215, 0.200      # head thickness and height
    parts = []
    # big striking block, two bands, the cracked middle, the wedge
    parts.append(box("Block", (HX + 0.012, 0.118, HZ + 0.012), (0, -0.160, 0), "stone", bevel=0.024))
    parts.append(box("Band1", (HX + 0.026, 0.036, HZ + 0.026), (0, -0.092, 0), "slate", bevel=0.009))
    # the cracked middle: a chunky rock with a domed top, split by the crack
    parts.append(box("Middle", (HX, 0.172, HZ), (0, 0.0, 0.0), "stone", bevel=0.040))
    parts.append(box("MiddleDomeA", (HX * 0.80, 0.066, 0.040), (0, -0.040, HZ / 2 + 0.002), "stone", bevel=0.014, rot=RX(-6)))
    parts.append(box("MiddleDomeB", (HX * 0.80, 0.066, 0.040), (0, 0.036, HZ / 2 + 0.002), "stone", bevel=0.014, rot=RX(6)))
    parts.append(box("Band2", (HX + 0.010, 0.036, HZ + 0.010), (0, 0.092, 0), "slate", bevel=0.009))
    parts.append(box("Wedge", (HX - 0.012, 0.116, HZ - 0.012), (0, 0.160, 0), "stone", bevel=0.016, taper_y=(0.34, 0.34)))
    # the crack across the top of the middle
    top = HZ / 2 + 0.010
    # handle: collar under the head, octagonal shaft, a band, the pommel
    z0 = -HZ / 2
    parts.append(cyl("Collar", 0.056, 0.040, 0.040, (0, 0, z0 - 0.014), (0, 0, -1), "slate", segs=8, bevel=0.005))
    SH = 0.385
    parts.append(cyl("Shaft", 0.0300, 0.0270, SH, (0, 0, z0 - 0.02 - SH / 2), (0, 0, -1), "wood", segs=8))
    parts.append(cyl("ShaftBand", 0.0410, 0.0410, 0.056, (0, 0, z0 - 0.02 - SH * 0.47), (0, 0, 1), "slate", segs=8, bevel=0.010))
    parts.append(cyl("Pommel", 0.0500, 0.0500, 0.076, (0, 0, z0 - 0.02 - SH - 0.020), (0, 0, 1), "slate", segs=8, bevel=0.017))
    join("Body", parts)

    # glowing parts: a crystal on each side with a sunburst of runes, and the light inside the crack
    glow = []
    C = Vector((0, 0.0, 0.0))            # centre of the sunburst on the side of the head (y, z)

    def stroke(x, s_, pts, w0, w1):
        """A rune stroke on the side face: a polyline in (y, z), each piece a flat bar; width goes w0 -> w1."""
        n = len(pts) - 1
        for i in range(n):
            (y0, z0_), (y1, z1) = pts[i], pts[i + 1]
            d = Vector((0, y1 - y0, z1 - z0_))
            ln = d.length
            ang = math.degrees(math.atan2(d.z, d.y))
            w = w0 + (w1 - w0) * (i + 0.5) / n
            glow.append(box("Rune", (0.005, ln + w * 0.6, w), (x + s_ * 0.0015, (y0 + y1) / 2, (z0_ + z1) / 2), "amber", rot=RX(ang)))

    def polar(a, r):
        return (C.y + math.cos(math.radians(a)) * r, C.z + math.sin(math.radians(a)) * r)

    for s_ in (1, -1):
        x = s_ * HX / 2
        glow.append(gem("Crystal", 0.034, (0.5, 1.0, 1.2), (x, C.y, C.z), "amber_core"))
        # cracks radiating from the crystal: thick at the root, thinner outward, most with a kink
        for a, r1, r2, kink in ((8, 0.050, 0.098, -14), (-28, 0.050, 0.092, 16), (-68, 0.048, 0.080, -18), (-112, 0.048, 0.078, 14),
                                (-150, 0.050, 0.094, -12), (172, 0.050, 0.100, 12)):
            mid = (r1 + r2) / 2
            stroke(x, s_, [polar(a, r1), polar(a + kink * 0.3, mid), polar(a + kink, r2)], 0.013, 0.006)
        # two square spirals, upper left and upper right, each on a short stalk
        for a, flip in ((52, 1), (128, -1)):
            base = Vector((0,) + polar(a, 0.048))
            tip = Vector((0,) + polar(a, 0.074))
            stroke(x, s_, [(base.y, base.z), (tip.y, tip.z)], 0.011, 0.008)
            u = Vector((0, flip, 0))
            k = 0.0115
            pts = [tip + Vector((0, 0, 0)), tip + Vector((0, 0, 1.9 * k)), tip + u * 2.3 * k + Vector((0, 0, 1.9 * k)),
                   tip + u * 2.3 * k + Vector((0, 0, 0.45 * k)), tip + u * 1.05 * k + Vector((0, 0, 0.45 * k)),
                   tip + u * 1.05 * k + Vector((0, 0, 1.15 * k))]
            stroke(x, s_, [(q.y, q.z) for q in pts], 0.0075, 0.0075)
        # the crack that runs from the crystal up to the top of the head, and the small diamond underneath
        stroke(x, s_, [polar(90, 0.046), (C.y - 0.006, C.z + 0.072), (C.y - 0.002, HZ / 2 + 0.006)], 0.011, 0.007)
        glow.append(box("Diamond", (0.005, 0.017, 0.017), (x + s_ * 0.0015, C.y, C.z - 0.078), "amber", rot=RX(45)))
    # the crack across the top: a dark split with light in it
    parts_top = box("CrackGlow", (HX * 0.86, 0.0055, 0.012), (0, -0.002, top + 0.006), "amber")
    glow.append(parts_top)
    join("Glow", glow)

    # origin = where the hand holds it, a little above the pommel end of the shaft
    hold = z0 - 0.02 - SH * 0.74
    shift_all((0, 0, -hold))
    print("hammer: head centre z = %.3f, head half-length (flat face) y = -0.219, wedge tip y = +0.218, bottom of head z = %.3f" % (-hold, z0 - hold))
    finish("StoneHammer")


# ====================================================================== thunder bow
def build_bow():
    """0.60 m tall, upper limb longer. The bow lies in the Y-Z plane: +Y is where the arrow flies, the tips curve
    back toward the archer (-Y). No string: Unity draws it between the two tip crystals. Each limb is its own
    object with its origin at the collar, so it can flex when drawn."""
    reset()
    S = 0.60 / 453.0     # metres per reference pixel

    def P(dx, dy):       # reference pixels (x toward the archer, y up) -> (Y, Z)
        return (-dx * S, dy * S)

    def limb(name, stations, sign):
        """stations: (dx, dy, depth_px, width_m). Cross-section: width along X, depth along Y."""
        rings, rail = [], []
        for dx, dy, dp, w in stations:
            y, z = P(dx, dy)
            d = dp * S
            rings.append([(-w / 2, y - d / 2, z), (w / 2, y - d / 2, z), (w / 2, y + d / 2, z), (-w / 2, y + d / 2, z)])
            # the copper rail runs along the archer side (the -Y face), a little proud of it
            rw, rd = w * 0.62, 0.0065
            yy = y - d / 2 - rd * 0.45
            rail.append([(-rw / 2, yy - rd / 2, z), (rw / 2, yy - rd / 2, z), (rw / 2, yy + rd / 2, z), (-rw / 2, yy + rd / 2, z)])
        if sign < 0:
            rings = [r[::-1] for r in rings]
            rail = [r[::-1] for r in rail]
        a = loft(name + "Body", rings, "slate", bevel=0.0035)
        b = loft(name + "Rail", rail, "copper", bevel=0.0012)
        # tip: a copper ring, then the crystal
        (dx0, dy0, _, _), (dx1, dy1, _, w1) = stations[-2], stations[-1]
        y0, z0 = P(dx0, dy0)
        y1, z1 = P(dx1, dy1)
        d = Vector((0, y1 - y0, z1 - z0)).normalized()
        tip = Vector((0, y1, z1))
        ring = cyl(name + "Ring", 0.0165, 0.0165, 0.015, tip + d * 0.005, d, "copper", segs=8, bevel=0.003)
        ob = join(name, [a, b, ring])
        crystal = gem("Crystal" + name[4:], 0.0165, (1.0, 1.0, 1.9), tip + d * 0.034, "violet",
                      rot=Vector((0, 0, 1)).rotation_difference(d).to_matrix().to_4x4())
        return ob, crystal, tip + d * 0.034

    W0, W1 = 0.040, 0.024
    # (dx toward the archer, dy up, depth, width). The jog two thirds of the way along each limb is the
    # "lightning bolt" step of the reference: the limb jumps sideways over a very short distance.
    up = [(0, 30, 36, W0), (-8, 72, 36, W0), (0, 112, 34, W0), (16, 146, 33, W0 * 0.95), (48, 152, 29, W0 * 0.9),
          (68, 188, 24, W0 * 0.8), (92, 224, 17, W0 * 0.68), (108, 243, 12, W1)]
    lo = [(0, -52, 36, W0), (4, -84, 34, W0), (12, -110, 32, W0 * 0.95), (40, -117, 28, W0 * 0.88),
          (58, -150, 21, W0 * 0.76), (80, -178, 14, W0 * 0.64), (94, -190, 11, W1)]
    top, c_top, p_top = limb("LimbTop", up, 1)
    bot, c_bot, p_bot = limb("LimbBottom", lo, -1)
    for ob, st in ((top, up), (bot, lo)):
        y, z = P(st[0][0], st[0][1])
        o = Vector((0, y, z))
        ob.data.transform(Matrix.Translation(-o))
        ob.location = o
    for c, p in ((c_top, p_top), (c_bot, p_bot)):
        c.data.transform(Matrix.Translation(-p))
        c.location = p

    # grip: cream collars, copper rings, a waisted wooden handle
    parts = []
    zt, zb = 30 * S, -52 * S
    # the collars sit over the roots of the limbs, which leaves room for the wooden handle between them
    parts.append(box("CollarTop", (0.072, 0.070, 0.034), (0, 0.0, zt + 0.004), "cream", bevel=0.012))
    parts.append(box("CollarBottom", (0.072, 0.070, 0.034), (0, -0.002, zb - 0.004), "cream", bevel=0.012))
    parts.append(cyl("RingTop", 0.0300, 0.0300, 0.011, (0, 0, zt - 0.0185), (0, 0, 1), "copper", segs=10, bevel=0.0025))
    parts.append(cyl("RingBottom", 0.0300, 0.0300, 0.011, (0, -0.001, zb + 0.0185), (0, 0, 1), "copper", segs=10, bevel=0.0025))
    mid = (zt + zb) / 2
    half = (zt - zb) / 2 - 0.023
    parts.append(cyl("GripUpper", 0.0205, 0.0250, half, (0, 0, mid + half / 2), (0, 0, 1), "wood", segs=8))
    parts.append(cyl("GripLower", 0.0250, 0.0205, half, (0, 0, mid - half / 2), (0, 0, 1), "wood", segs=8))
    join("Grip", parts)
    # origin = middle of the grip
    shift_all((0, 0, -mid))
    print("bow: string anchors (crystal centres) top (0, %.4f, %.4f) bottom (0, %.4f, %.4f)" % (p_top.y, p_top.z - mid, p_bot.y, p_bot.z - mid))
    finish("ThunderBow")


# ====================================================================== laser visor
def build_visor():
    """0.15 m wide. X = width, +Y = forward (the lens faces +Y), Z up. Origin: middle of the frame.
    Frame (with a nose notch and a recessed lens), two cream hinge blocks per side, two temple arms (own objects,
    origin at the hinge), the lens as its own glowing object."""
    reset()
    S = 0.150 / 500.0     # metres per reference pixel (front view: the frame is 500 px wide)

    def outline(hw, top, bottom, arch, arch_in, arch_out, ch):
        """Rounded rectangle with a nose arch in the bottom edge, counter-clockwise seen from +Y... (x, z) in px."""
        return [(-hw + ch, top), (-hw, top - ch), (-hw, bottom + ch), (-hw + ch, bottom),
                (-arch_out, bottom), (-arch_in, arch), (arch_in, arch), (arch_out, bottom),
                (hw - ch, bottom), (hw, bottom + ch), (hw, top - ch), (hw - ch, top)]

    D = 0.026
    outer = [(x * S, z * S) for x, z in outline(250, 92, -93, -58, 55, 95, 28)]
    frame = extrude_poly("Frame", outer, D, "slate", plane="XZ", bevel=0.0048)
    lens_px = outline(206, 54, -62, -28, 42, 80, 14)
    lens = [(x * S, z * S) for x, z in lens_px]
    cutter = extrude_poly("LensCut", lens, 0.02, "slate_dark", plane="XZ", bevel=0.0012)
    cutter.location = (0, D / 2 + 0.01 - 0.0065, 0)
    cut(frame, cutter)
    parts = [frame]
    # hinge blocks: two stacked cream blocks at each end of the frame
    for s in (1, -1):
        for k in (1, -1):
            parts.append(box("Hinge", (0.013, 0.021, 0.0150), (s * 0.0765, -0.0035, k * 0.0082 + 0.0005), "cream", bevel=0.0032))
    join("Frame", parts)

    # the lens: a flat face at the bottom of the recess
    bm = bmesh.new()
    inset = 0.0012
    vs = [bm.verts.new((x * (1 - inset / 0.06), D / 2 - 0.0062, z * (1 - inset / 0.02))) for x, z in lens]
    bm.faces.new(vs)
    lens_ob = obj_from_bm(bm, "Lens", "magenta")
    if lens_ob.data.polygons[0].normal.y < 0:
        lens_ob.data.flip_normals()

    # temple arms: side profile (y, z); straight back, then an ear hook that drops down
    prof = [(0.000, 0.0135), (-0.082, 0.0135), (-0.103, 0.0050), (-0.1165, -0.0240), (-0.1140, -0.0300), (-0.1040, -0.0300),
            (-0.0930, -0.0085), (-0.0760, -0.0105), (0.000, -0.0135)]
    for s, tag in ((1, "R"), (-1, "L")):
        arm = extrude_poly("Arm" + tag, prof, 0.0125, "slate", plane="YZ", bevel=0.0036)
        for i in range(3):   # three vent slots through the arm
            c = box("Slot", (0.03, 0.0032, 0.0105), (0, -0.022 - i * 0.0105, 0.0), "ink", bevel=0.0012)
            cut(arm, c)
        hinge = Vector((s * 0.0745, -0.014, 0.0))
        arm.location = hinge
    print("visor: lens centre (0, %.4f, 0), frame depth %.3f" % (D / 2 - 0.0062, D))
    finish("LaserVisor")


for w in which:
    {"hammer": build_hammer, "bow": build_bow, "visor": build_visor}[w]()
print("exported", which)
