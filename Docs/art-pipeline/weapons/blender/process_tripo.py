"""Turns the high-quality Tripo models (about 1.9 M triangles, 4096 textures) into game assets (run headless):
  Blender -b --python process_tripo.py -- <weapons_docs_dir> <out_dir> [hammer|bow|visor ...]
For each weapon: decimate, put it at real size with a known orientation, shrink the texture to 1024, write an
emission map from the glowing colours, fix what Tripo guessed wrong, split off the parts that have to move, export FBX.
Axes after this script (Blender, Z up): see each function. Unity import maps Blender (x, y, z) to (-x, z, -y).
"""
import bpy, bmesh, sys, os, math
import numpy as np
from mathutils import Vector, Matrix

args = sys.argv[sys.argv.index("--") + 1:]
docs, out_dir = args[0], args[1]
which = args[2:] or ["hammer", "bow", "visor"]
TEX = 1024


def load(glb, target_tris):
    """Import the high-poly model, make a decimated copy with fresh UVs, and bake the high-poly colour onto it.
    (Decimating alone wrecks the original UVs: triangles end up stretched across unrelated texture islands,
    which shows as pale hairlines all over the surface.)"""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=glb)
    src = [o for o in bpy.data.objects if o.type == "MESH"][0]
    for o in list(bpy.data.objects):
        if o is not src:
            bpy.data.objects.remove(o)
    bpy.ops.object.select_all(action="DESELECT")
    src.select_set(True)
    bpy.context.view_layer.objects.active = src
    src.parent = None
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    tris = sum(len(p.vertices) - 2 for p in src.data.polygons)
    # a metal has no diffuse colour, so anything Tripo marked metallic (the visor lens) would bake black:
    # bake the plain base colour instead
    for m in src.data.materials:
        for n in m.node_tree.nodes:
            if n.type == "BSDF_PRINCIPLED":
                for l in list(n.inputs["Metallic"].links):
                    m.node_tree.links.remove(l)
                n.inputs["Metallic"].default_value = 0.0
    # the low-poly copy
    ob = src.copy()
    ob.data = src.data.copy()
    bpy.context.scene.collection.objects.link(ob)
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    # The imported mesh has separate vertices along every UV seam. Decimating it like that lets the two sides
    # of each seam shrink independently and hairline cracks open up, so weld the seams first.
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.remove_doubles(threshold=1e-5)
    bpy.ops.object.mode_set(mode="OBJECT")
    mod = ob.modifiers.new("dec", "DECIMATE")
    mod.ratio = min(1.0, target_tris / tris)
    mod.use_collapse_triangulate = True
    bpy.ops.object.modifier_apply(modifier=mod.name)
    print("  decimated %d -> %d tris" % (tris, sum(len(p.vertices) - 2 for p in ob.data.polygons)))
    # new UVs
    while ob.data.uv_layers:
        ob.data.uv_layers.remove(ob.data.uv_layers[0])
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(82), island_margin=0.004, area_weight=0.0)
    bpy.ops.object.mode_set(mode="OBJECT")
    # bake target
    img = bpy.data.images.new("Bake", TEX, TEX, alpha=False)
    mat = bpy.data.materials.new("BakeTarget")
    mat.use_nodes = True
    node = mat.node_tree.nodes.new("ShaderNodeTexImage")
    node.image = img
    mat.node_tree.nodes.active = node
    ob.data.materials.clear()
    ob.data.materials.append(mat)
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = 1
    sc.render.bake.use_selected_to_active = True
    sc.render.bake.use_pass_direct = False
    sc.render.bake.use_pass_indirect = False
    sc.render.bake.use_pass_color = True
    sc.render.bake.cage_extrusion = 0.02
    sc.render.bake.max_ray_distance = 0.06
    sc.render.bake.margin = 8
    bpy.ops.object.select_all(action="DESELECT")
    src.select_set(True)
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.bake(type="DIFFUSE")
    px = np.array(img.pixels[:], dtype=np.float32).reshape(TEX, TEX, 4)
    lit = px[..., :3][px[..., :3].sum(axis=2) > 0.05]
    print("  baked: covered %.0f%%, brightest %s, mean %s" % (100 * len(lit) / (TEX * TEX), np.round(np.percentile(lit, 99, axis=0), 2), np.round(lit.mean(axis=0), 2)))
    bpy.data.objects.remove(src)
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    return ob, px


def transform(ob, m):
    ob.data.transform(m)
    ob.data.update()


def bounds(ob):
    co = np.array([v.co[:] for v in ob.data.vertices])
    return co.min(axis=0), co.max(axis=0)


def face_data(ob):
    """Per polygon: centre, normal, uv triangle list."""
    me = ob.data
    uv = me.uv_layers.active.data
    out = []
    for p in me.polygons:
        out.append((Vector(p.center), Vector(p.normal), [Vector(uv[li].uv) for li in p.loop_indices], p.index))
    return out


def sample(px, uv):
    x = min(TEX - 1, max(0, int(uv.x % 1.0 * TEX)))
    y = min(TEX - 1, max(0, int(uv.y % 1.0 * TEX)))
    return px[y, x, :3]


def face_color(px, uvs):
    c = sum(uvs, Vector((0, 0))) / len(uvs)
    return sample(px, c)


def paint(px_list, uvs, colors, grow=1.5):
    """Fill one UV triangle/polygon in every image of px_list with the matching colour (None = leave)."""
    pts = np.array([[u.x * TEX, u.y * TEX] for u in uvs])
    x0, y0 = np.floor(pts.min(axis=0) - grow).astype(int)
    x1, y1 = np.ceil(pts.max(axis=0) + grow).astype(int)
    x0, y0, x1, y1 = max(0, x0), max(0, y0), min(TEX - 1, x1), min(TEX - 1, y1)
    if x1 < x0 or y1 < y0:
        return
    ys, xs = np.mgrid[y0:y1 + 1, x0:x1 + 1]
    P = np.stack([xs + 0.5, ys + 0.5], axis=-1)
    inside = np.zeros(xs.shape, bool)
    for i in range(1, len(pts) - 1):
        a, b, c = pts[0], pts[i], pts[i + 1]
        d = (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])
        if abs(d) < 1e-9:
            continue
        w1 = ((P[..., 0] - a[0]) * (c[1] - a[1]) - (P[..., 1] - a[1]) * (c[0] - a[0])) / d
        w2 = ((b[0] - a[0]) * (P[..., 1] - a[1]) - (b[1] - a[1]) * (P[..., 0] - a[0])) / d
        e = grow / max(1.0, math.sqrt(abs(d)))
        inside |= (w1 >= -e) & (w2 >= -e) & (w1 + w2 <= 1 + e)
    for px, col in zip(px_list, colors):
        if col is not None:
            px[y0:y1 + 1, x0:x1 + 1][inside] = (*col, 1.0)


def emission_from(px, test):
    r, g, b = px[..., 0], px[..., 1], px[..., 2]
    m = test(r, g, b)
    em = np.zeros_like(px)
    em[..., 3] = 1.0
    em[m, :3] = px[m, :3]
    return em


def pad(ob_list, images, steps=400):
    """Edge padding: grow every UV island outward until the whole image is filled. The atlas has thousands of
    small islands; any empty (black) texel between them bleeds into the smaller mip levels and shows up as
    pale or dark hairlines along every seam."""
    cover = np.zeros((TEX, TEX, 4), np.float32)
    for ob in ob_list:
        for c, n, uvs, i in face_data(ob):
            paint([cover], uvs, [(1.0, 1.0, 1.0)], grow=0.0)
    filled = cover[..., 0] > 0.5
    for _ in range(steps):
        new = filled.copy()
        acc = [np.zeros_like(im) for im in images]
        cnt = np.zeros((TEX, TEX), np.float32)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            src = np.roll(filled, (dy, dx), axis=(0, 1))
            for k, im in enumerate(images):
                acc[k] += np.roll(im, (dy, dx), axis=(0, 1)) * src[..., None]
            cnt += src
        grow = (~filled) & (cnt > 0)
        for k, im in enumerate(images):
            im[grow] = acc[k][grow] / cnt[grow][:, None]
        new |= grow
        filled = new
        if filled.all():
            break


def save(px, name, jpg=False):
    img = bpy.data.images.new(name, TEX, TEX, alpha=False)
    img.pixels = px.reshape(-1).tolist()
    img.filepath_raw = os.path.join(out_dir, name + (".jpg" if jpg else ".png"))
    img.file_format = "JPEG" if jpg else "PNG"
    img.save()


def split(ob, name, keep_test, origin=None):
    """Cut the faces whose centre passes keep_test off into a new object (open edges are capped)."""
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    for p in ob.data.polygons:
        p.select = keep_test(Vector(p.center))
    for e in ob.data.edges:
        e.select = False
    for v in ob.data.vertices:
        v.select = False
    for p in ob.data.polygons:
        if p.select:
            for vi in p.vertices:
                ob.data.vertices[vi].select = True
    before = set(bpy.data.objects)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_mode(type="FACE")
    bpy.ops.mesh.separate(type="SELECTED")
    bpy.ops.object.mode_set(mode="OBJECT")
    new = [o for o in bpy.data.objects if o not in before][0]
    new.name = name
    if origin is not None:
        o = Vector(origin)
        new.data.transform(Matrix.Translation(-o))
        new.location = o
    return new


def cut_plane(ob, co, no):
    """Slice the mesh along a plane so a later split follows a clean line."""
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], plane_co=Vector(co), plane_no=Vector(no))
    bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 4])
    bm.to_mesh(ob.data)
    bm.free()
    ob.data.update()


def finish(name):
    for o in bpy.data.objects:
        if o.type != "MESH":
            continue
        bm = bmesh.new()                       # splitting can leave stray vertices behind
        bm.from_mesh(o.data)
        bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context="VERTS")
        bm.to_mesh(o.data)
        bm.free()
        for p in o.data.polygons:
            p.use_smooth = False
        o.data.materials.clear()
        print("  object", o.name, "tris", sum(len(p.vertices) - 2 for p in o.data.polygons), "origin", tuple(round(c, 4) for c in o.location))
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.export_scene.fbx(filepath=os.path.join(out_dir, name + ".fbx"), use_selection=True, apply_scale_options="FBX_SCALE_ALL",
                             axis_forward="-Z", axis_up="Y", bake_space_transform=True, mesh_smooth_type="FACE", path_mode="STRIP")
    print(name, "total tris", sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in bpy.data.objects if o.type == "MESH"))


# ====================================================================== hammer
def hammer():
    """After: handle along -Z, head long axis Y with the flat striking face at -Y and the wedge at +Y.
    Origin at the hold point on the handle. Total length 0.65 m."""
    ob, px = load(os.path.join(docs, "stone-hammer/tripo-output/stone-hammer-hq.glb"), 10000)
    lo, hi = bounds(ob)
    size = hi - lo
    if size[0] > size[1]:                      # head long axis must be Y
        transform(ob, Matrix.Rotation(math.radians(90), 4, "Z"))
        lo, hi = bounds(ob)
    transform(ob, Matrix.Translation((-(lo[0] + hi[0]) / 2, -(lo[1] + hi[1]) / 2, -lo[2])))
    k = 0.65 / (hi[2] - lo[2])
    transform(ob, Matrix.Scale(k, 4))
    lo, hi = bounds(ob)
    # which end is the wedge: the end whose outermost slice is smaller
    co = np.array([v.co[:] for v in ob.data.vertices])
    head = co[co[:, 2] > hi[2] * 0.72]
    def spread(sel):
        return np.ptp(sel[:, 0]) * np.ptp(sel[:, 2])
    a = spread(head[head[:, 1] < lo[1] + 0.02])
    b = spread(head[head[:, 1] > hi[1] - 0.02])
    if a < b:                                   # the small end is at -Y: turn it round
        transform(ob, Matrix.Rotation(math.radians(180), 4, "Z"))
    transform(ob, Matrix.Translation((0, 0, -0.14)))    # hold point: 14 cm above the pommel end
    em = emission_from(px, lambda r, g, b: (r > 0.74) & (g > r * 0.66) & (b < r * 0.5) & (g > 0.5))
    pad([ob], [px, em])
    save(px, "StoneHammer_BaseColor")
    save(em, "StoneHammer_Emission")
    ob.name = "Body"
    lo, hi = bounds(ob)
    print("  hammer bounds", np.round(lo, 3), np.round(hi, 3), "emissive pixels %.2f%%" % (100 * (em[..., :3].sum(axis=2) > 0).mean()))
    finish("StoneHammer")


# ====================================================================== bow
def bow():
    """After: bow in the Y-Z plane, +Y is where the arrow flies (the grip is the forward-most part, the tips
    curve back to -Y), the longer limb on top. Origin at the middle of the grip. About 0.66 m tall.
    Objects: Grip, LimbTop, LimbBottom (origin where they leave the collar)."""
    ob, px = load(os.path.join(docs, "thunder-bow/tripo-output/thunder-bow-hq.glb"), 9000)
    lo, hi = bounds(ob)
    size = hi - lo
    if size[0] > size[1]:                      # thickness must be X
        transform(ob, Matrix.Rotation(math.radians(90), 4, "Z"))
        lo, hi = bounds(ob)
    transform(ob, Matrix.Translation((-(lo[0] + hi[0]) / 2, -(lo[1] + hi[1]) / 2, -(lo[2] + hi[2]) / 2)))
    transform(ob, Matrix.Scale(0.66 / (hi[2] - lo[2]), 4))
    fd = face_data(ob)
    # the cream collars mark the grip
    # (only look around the middle: highlights on the tip rings and crystals are pale too)
    cream = [c for c, n, uvs, i in fd if abs(c.z) < 0.17
             and (lambda q: q[0] > 0.78 and q[1] > 0.70 and q[2] > 0.55 and q[0] - q[2] < 0.32)(face_color(px, uvs))]
    zs = sorted(c.z for c in cream)
    gap = max(range(len(zs) - 1), key=lambda i: zs[i + 1] - zs[i])
    lower, upper = zs[:gap + 1], zs[gap + 1:]
    grip_y = sum(c.y for c in cream) / len(cream)
    if grip_y < 0:                              # grip must be forward (+Y)
        transform(ob, Matrix.Rotation(math.radians(180), 4, "Z"))
    mid = (lower[-1] + upper[0]) / 2
    if mid > 0:                                 # grip above the middle: the long limb is below, turn it over
        transform(ob, Matrix.Rotation(math.radians(180), 4, "Y"))
        lower, upper = [-z for z in reversed(upper)], [-z for z in reversed(lower)]
        mid = -mid
    transform(ob, Matrix.Translation((0, 0, -mid)))
    z_top, z_bot = upper[-1] - mid + 0.002, lower[0] - mid - 0.002
    # the archer-side faces of the lower limb came out copper: paint them the limb colour, like the upper limb
    slate = np.array([0.36, 0.38, 0.44])
    fd = face_data(ob)
    for c, n, uvs, i in fd:
        if c.z < z_bot - 0.01 and n.y < -0.55:
            col = face_color(px, uvs)
            if col[0] > col[2] + 0.10 and not (col[2] > 0.6 and col[0] > 0.5 and col[1] < 0.55):   # warm, and not the violet crystal
                paint([px], uvs, [slate])
    em = emission_from(px, lambda r, g, b: (b > 0.62) & (b > g * 1.35) & (r > 0.42) & (r < b * 1.05))
    pad([ob], [px, em])
    save(px, "ThunderBow_BaseColor")
    save(em, "ThunderBow_Emission")
    # split the limbs off at the outer edges of the collars
    cut_plane(ob, (0, 0, z_top), (0, 0, 1))
    cut_plane(ob, (0, 0, z_bot), (0, 0, 1))
    def y_at(z):
        sel = [v.co.y for v in ob.data.vertices if abs(v.co.z - z) < 0.004]
        return sum(sel) / len(sel) if sel else 0.0
    top = split(ob, "LimbTop", lambda c: c.z > z_top, (0, y_at(z_top), z_top))
    bot = split(ob, "LimbBottom", lambda c: c.z < z_bot, (0, y_at(z_bot), z_bot))
    ob.name = "Grip"
    for limb, s in ((top, 1), (bot, -1)):
        tip = max((limb.matrix_world @ v.co for v in limb.data.vertices), key=lambda p: p.z * s)
        print("  %s tip (string anchor) %s" % (limb.name, tuple(round(c, 4) for c in tip)))
    finish("ThunderBow")


# ====================================================================== visor
def visor():
    """After: X = width, the lens faces +Y, the arms run back to -Y, Z up. Origin: middle of the frame.
    0.16 m wide. Objects: Frame, ArmL, ArmR (origin at the hinge), Lens (see make_lens)."""
    ob, px = load(os.path.join(docs, "laser-visor/tripo-output/laser-visor-hq.glb"), 9000)
    lo, hi = bounds(ob)
    size = hi - lo
    # width (lens) must be X: the lens faces are magenta, their normals point along the lens axis
    fd = face_data(ob)
    is_mag = lambda q: q[0] > 0.6 and q[2] > 0.5 and q[1] < 0.42
    mag = [(c, n) for c, n, uvs, i in fd if is_mag(face_color(px, uvs))]
    nx = sum(abs(n.x) for c, n in mag)
    ny = sum(abs(n.y) for c, n in mag)
    if nx > ny:
        transform(ob, Matrix.Rotation(math.radians(90), 4, "Z"))
    fd = face_data(ob)
    mag = [(c, n) for c, n, uvs, i in fd if is_mag(face_color(px, uvs))]
    if sum(n.y for c, n in mag) < 0:
        transform(ob, Matrix.Rotation(math.radians(180), 4, "Z"))
    lo, hi = bounds(ob)
    transform(ob, Matrix.Scale(0.16 / (hi[0] - lo[0]), 4))
    fd = face_data(ob)
    mag = [c for c, n, uvs, i in fd if is_mag(face_color(px, uvs)) and n.y > 0.5]
    lx0, lx1 = min(c.x for c in mag), max(c.x for c in mag)
    lz0, lz1 = min(c.z for c in mag), max(c.z for c in mag)
    lens_y = sum(c.y for c in mag) / len(mag)
    transform(ob, Matrix.Translation((-(lx0 + lx1) / 2, -lens_y, -(lz0 + lz1) / 2)))
    hw, z0, z1 = (lx1 - lx0) / 2, lz0 - (lz0 + lz1) / 2, lz1 - (lz0 + lz1) / 2
    # the inside of the lens (what the wearer would see from behind): faces just behind the lens that look backwards
    fd = face_data(ob)
    back = [(c, n, uvs) for c, n, uvs, i in fd if n.y < -0.6 and abs(c.x) < hw * 0.985 and z0 < c.z < z1 and -0.03 < c.y < 0.0]
    if back:
        ys = sorted(c.y for c, n, uvs in back)
        panel_y = ys[len(ys) // 2]                 # the recessed panel is where most of these faces are
        mg = np.array([1.0, 0.12, 0.82])
        em0 = emission_from(px, lambda r, g, b: (r > 0.6) & (b > 0.5) & (g < 0.42))
        n_p = 0
        for c, n, uvs in back:
            if abs(c.y - panel_y) < 0.0035:
                paint([px], uvs, [mg])
                n_p += 1
        print("  painted the inside of the lens: %d faces at y = %.4f" % (n_p, panel_y))
    em = emission_from(px, lambda r, g, b: (r > 0.6) & (b > 0.5) & (g < 0.42))
    pad([ob], [px, em])
    save(px, "LaserVisor_BaseColor")
    save(em, "LaserVisor_Emission")
    # arms: everything behind the hinge blocks
    # the cream hinge blocks sit at the two ends of the frame; the arms start right behind them
    cream = sorted(c.y for c, n, uvs, i in fd if abs(c.x) > hw * 0.9 and c.y > -0.07
                   and (lambda q: q[0] > 0.8 and q[1] > 0.74 and q[2] > 0.6)(face_color(px, uvs)))
    y_cut = cream[max(0, len(cream) // 25)] - 0.0008 if cream else -0.03
    print("  hinge blocks: %d cream faces, cut at y = %.4f" % (len(cream), y_cut))
    cut_plane(ob, (0, y_cut, 0), (0, 1, 0))
    arm_z = lambda sgn: float(np.mean([v.co.z for v in ob.data.vertices if abs(v.co.y - y_cut) < 0.003 and v.co.x * sgn > 0] or [0]))
    arm_x = lambda sgn: float(np.mean([v.co.x for v in ob.data.vertices if abs(v.co.y - y_cut) < 0.003 and v.co.x * sgn > 0] or [sgn * 0.07]))
    r = split(ob, "ArmR", lambda c: c.y < y_cut and c.x > 0, (arm_x(1), y_cut, arm_z(1)))
    l = split(ob, "ArmL", lambda c: c.y < y_cut and c.x < 0, (arm_x(-1), y_cut, arm_z(-1)))
    ob.name = "Frame"
    lo, hi = bounds(ob)
    print("  visor frame bounds", np.round(lo, 3), np.round(hi, 3), "hinge cut y = %.4f" % y_cut)
    make_lens(ob, px, is_mag, panel_y if back else -0.02)
    finish("LaserVisor")


def make_lens(frame, px, is_mag, panel_y):
    """The lens becomes its own see-through object (user 2026-11-24: tinted glass). The magenta faces (front of the
    lens and the panel behind it) leave the frame, the hole gets an inner wall from the front rim back to the
    panel, and the front faces become the object Lens: one sheet, drawn two-sided, uv = 0..1 across the lens."""
    bm = bmesh.new()
    bm.from_mesh(frame.data)
    bm.faces.ensure_lookup_table()
    uvl = bm.loops.layers.uv.active

    def col(f):
        return sample(px, sum((l[uvl].uv for l in f.loops), Vector((0, 0))) / len(f.loops))

    mag = [f for f in bm.faces if is_mag(col(f)) and abs(f.normal.y) > 0.3]
    front = [f for f in mag if f.normal.y > 0]
    rear = [f for f in mag if f.normal.y < 0]
    # a frame-coloured texel for the new inner wall: the face highest up on the frame
    top = max((f for f in bm.faces if f not in mag), key=lambda f: f.calc_center_median().z)
    dark_uv = sum((l[uvl].uv for l in top.loops), Vector((0, 0))) / len(top.loops)

    # Lens object from the front faces
    verts, faces, index = [], [], {}
    for f in front:
        ids = []
        for v in f.verts:
            if v.index not in index:
                index[v.index] = len(verts)
                verts.append(v.co.copy())
            ids.append(index[v.index])
        faces.append(ids)
    me = bpy.data.meshes.new("Lens")
    me.from_pydata([tuple(v) for v in verts], [], faces)
    xs, zs = [v.x for v in verts], [v.z for v in verts]
    uv = me.uv_layers.new(name="UVMap")
    for poly in me.polygons:
        for li, vi in zip(poly.loop_indices, poly.vertices):
            c = me.vertices[vi].co
            uv.data[li].uv = ((c.x - min(xs)) / (max(xs) - min(xs)), (c.z - min(zs)) / (max(zs) - min(zs)))
    me.update()
    lens = bpy.data.objects.new("Lens", me)
    bpy.context.collection.objects.link(lens)

    # hole in the frame, with an inner wall
    y_front = sum(f.calc_center_median().y for f in front) / len(front)
    bmesh.ops.delete(bm, geom=front + rear, context="FACES")
    rim = [e for e in bm.edges if len(e.link_faces) == 1 and all(abs(v.co.y - y_front) < 0.004 for v in e.verts)]
    r = bmesh.ops.extrude_edge_only(bm, edges=rim)
    for v in (g for g in r["geom"] if isinstance(g, bmesh.types.BMVert)):
        v.co.y = panel_y
    wall = [g for g in r["geom"] if isinstance(g, bmesh.types.BMFace)]
    for f in wall:
        for l in f.loops:
            l[uvl].uv = dark_uv
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    probe = max(bm.faces, key=lambda f: f.calc_center_median().z)
    if probe.normal.z < 0:
        bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
    bm.to_mesh(frame.data)
    bm.free()
    frame.data.update()
    print("  lens: %d front faces, %d rear faces removed, rim %d edges, wall %d faces, y %.4f -> %.4f, size %.3f x %.3f"
          % (len(front), len(rear), len(rim), len(wall), y_front, panel_y, max(xs) - min(xs), max(zs) - min(zs)))


for w in which:
    print(w)
    {"hammer": hammer, "bow": bow, "visor": visor}[w]()
print("done", which)
