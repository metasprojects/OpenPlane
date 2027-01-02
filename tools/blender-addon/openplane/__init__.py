# SPDX-License-Identifier: GPL-3.0-or-later
"""OpenPlane for Blender: "Send to OpenPlane" and "Get from OpenPlane".

The two programs only pass files to each other, through two folders inside OpenPlane's own data folder:
"Blender/To OpenPlane" and "Blender/From OpenPlane". Nothing goes over the network.
"""

bl_info = {
    "name": "OpenPlane",
    "author": "Meta",
    "version": (0, 3, 0),
    "blender": (4, 2, 0),
    "location": "3D view > Sidebar (N) > OpenPlane",
    "description": "Send your planes to OpenPlane and get them back",
    "category": "Import-Export",
}

import os
import re
import sys
import time

import bpy
from bpy.app.handlers import persistent


# ---------------------------------------------------------------- folders and names

def default_folder():
    """Where OpenPlane keeps its data on this computer."""
    if sys.platform == "win32":
        local = os.environ.get("LOCALAPPDATA") or os.path.join(os.path.expanduser("~"), "AppData", "Local")
    else:
        # (Blender from Flatpak or Snap has a data folder of its own; OpenPlane's is the ordinary one.)
        local = os.path.join(os.path.expanduser("~"), ".local", "share")
        other = os.environ.get("XDG_DATA_HOME")
        if other and os.path.isdir(os.path.join(other, "OpenPlane")):
            local = other
    return os.path.join(local, "OpenPlane")


def folder(which):
    """The "To OpenPlane" or "From OpenPlane" folder."""
    addon = bpy.context.preferences.addons.get(__package__)
    chosen = bpy.path.abspath(addon.preferences.folder) if addon and addon.preferences and addon.preferences.folder else ""
    return os.path.join(chosen or default_folder(), "Blender", which)


def plain(name):
    """A name that is also a file name everywhere."""
    name = re.sub(r'[<>:"/\\|?*\x00-\x1f]', " ", name or "")
    name = re.sub(r"\s+", " ", name).strip(" .")[:80].strip(" .")
    return name or "My plane"


def name_of(scene):
    """What the plane is called: what the player typed, else the .blend file's name."""
    if scene.openplane.name.strip():
        return plain(scene.openplane.name)
    return plain(os.path.splitext(os.path.basename(bpy.data.filepath))[0])


def planes():
    """The planes OpenPlane sent here, newest first: (name, path, time)."""
    here = folder("From OpenPlane")
    found = []
    try:
        for f in os.scandir(here):
            if f.is_file() and f.name.lower().endswith(".glb") and not f.name.startswith("."):
                found.append((f.name[:-4], f.path, f.stat().st_mtime))
    except OSError:
        pass
    return sorted(found, key=lambda p: -p[2])


# ---------------------------------------------------------------- sending

def solid(o):
    return o.type in {"MESH", "CURVE", "SURFACE", "META", "FONT"}


def send(context, only_selected):
    """Writes the model for OpenPlane. Returns (name, how many parts, bytes)."""
    parts = [o for o in (context.selected_objects if only_selected else context.visible_objects) if solid(o)]
    if not parts:
        raise RuntimeError("Nothing is selected" if only_selected else "There is nothing to send: no visible object has a shape")
    into = folder("To OpenPlane")
    os.makedirs(into, exist_ok=True)
    name = name_of(context.scene)
    # Under a name OpenPlane passes over, so it never reads half a file.
    half = os.path.join(into, f".sending-{os.getpid()}.glb")
    moving = [o for o in context.scene.objects if o.animation_data]
    tracks = any(o.animation_data.nla_tracks for o in moving)
    options = {
        "filepath": half, "export_format": "GLB", "export_yup": True, "export_apply": True, "export_extras": True,
        "export_cameras": False, "export_lights": False, "export_animations": bool(moving),
        "export_animation_mode": "NLA_TRACKS" if tracks else "ACTIONS",
        "use_selection": only_selected, "use_visible": not only_selected,
    }
    known = bpy.ops.export_scene.gltf.get_rna_type().properties.keys()
    try:
        bpy.ops.export_scene.gltf(**{k: v for k, v in options.items() if k in known})
        size = os.path.getsize(half)
        os.replace(half, os.path.join(into, name + ".glb"))
    finally:
        if os.path.exists(half):
            os.remove(half)
    return name, len(parts), size


class OPENPLANE_OT_send(bpy.types.Operator):
    """Hands what you see (or what is selected) to OpenPlane. Send it again after a change and the plane there follows"""
    bl_idname = "openplane.send"
    bl_label = "Send to OpenPlane"
    bl_options = {"REGISTER"}

    @classmethod
    def poll(cls, context):
        return context.mode == "OBJECT"

    def execute(self, context):
        try:
            name, parts, size = send(context, context.scene.openplane.only_selected)
        except (RuntimeError, OSError) as e:
            self.report({"ERROR"}, str(e).strip())
            return {"CANCELLED"}
        self.report({"INFO"}, f'Sent "{name}" ({parts} part{"" if parts == 1 else "s"}, {size / 1e6:.1f} MB). It is in OpenPlane now, if OpenPlane is open')
        return {"FINISHED"}


@persistent
def after_saving(*_):
    """Ctrl+S sends the plane too, when the player asked for that."""
    context = bpy.context
    scene = getattr(context, "scene", None)
    if scene is None or not scene.openplane.on_save:
        return
    try:
        name, parts, _size = send(context, scene.openplane.only_selected)
        print(f'OpenPlane: sent "{name}" ({parts} parts)')
    except Exception as e:                              # saving must never fail because of us
        print("OpenPlane: not sent:", e)


# ---------------------------------------------------------------- getting

class OPENPLANE_OT_get(bpy.types.Operator):
    """Brings a plane in that you sent from OpenPlane, into a collection of its own"""
    bl_idname = "openplane.get"
    bl_label = "Get from OpenPlane"
    bl_options = {"REGISTER", "UNDO"}

    path: bpy.props.StringProperty(options={"HIDDEN", "SKIP_SAVE"})

    @classmethod
    def poll(cls, context):
        return context.mode == "OBJECT"

    def invoke(self, context, event):
        if self.path:
            return self.execute(context)
        bpy.ops.wm.call_menu(name=OPENPLANE_MT_get.bl_idname)
        return {"FINISHED"}

    def execute(self, context):
        path = self.path or next((p[1] for p in planes()), "")
        if not path or not os.path.isfile(path):
            self.report({"ERROR"}, 'Nothing here yet. In OpenPlane: "Use in other programs", "Send to Blender"')
            return {"CANCELLED"}
        name = os.path.splitext(os.path.basename(path))[0]
        home = bpy.data.collections.new(name)
        context.scene.collection.children.link(home)
        before = context.view_layer.active_layer_collection
        context.view_layer.active_layer_collection = context.view_layer.layer_collection.children[home.name]
        try:
            bpy.ops.import_scene.gltf(filepath=path)
        except RuntimeError as e:
            self.report({"ERROR"}, str(e).strip())
            return {"CANCELLED"}
        finally:
            context.view_layer.active_layer_collection = before
        context.scene.openplane.name = name
        self.report({"INFO"}, f'"{name}" is here: {len(home.all_objects)} objects')
        return {"FINISHED"}


def ago(then):
    minutes = max(0, int((time.time() - then) / 60))
    if minutes < 60:
        return "now" if minutes < 1 else f"{minutes} min ago"
    return f"{minutes // 60} h ago" if minutes < 48 * 60 else f"{minutes // 1440} days ago"


class OPENPLANE_MT_get(bpy.types.Menu):
    bl_idname = "OPENPLANE_MT_get"
    bl_label = "Get from OpenPlane"

    def draw(self, context):
        here = planes()
        for name, path, when in here[:20]:
            self.layout.operator(OPENPLANE_OT_get.bl_idname, text=f"{name}  ({ago(when)})", icon="MESH_DATA", translate=False).path = path
        if not here:
            self.layout.label(text='In OpenPlane: "Use in other programs", "Send to Blender"')


# ---------------------------------------------------------------- what the player sees

class OpenPlaneScene(bpy.types.PropertyGroup):
    name: bpy.props.StringProperty(name="Name", description="What the plane is called in OpenPlane. Empty: the name of this file")
    only_selected: bpy.props.BoolProperty(name="Only what is selected", description="Off: everything you can see")
    on_save: bpy.props.BoolProperty(name="Send each time I save", description="Save this file (Ctrl S) and the plane in OpenPlane follows")


class OPENPLANE_PT_panel(bpy.types.Panel):
    bl_label = "OpenPlane"
    bl_idname = "OPENPLANE_PT_panel"
    bl_space_type = "VIEW_3D"
    bl_region_type = "UI"
    bl_category = "OpenPlane"

    def draw(self, context):
        layout, mine = self.layout, context.scene.openplane
        column = layout.column(align=True)
        column.label(text="Name")
        column.prop(mine, "name", text="", placeholder=name_of(context.scene)) if bpy.app.version >= (4, 1, 0) else column.prop(mine, "name", text="")
        big = layout.column()
        big.scale_y = 1.6
        big.operator(OPENPLANE_OT_send.bl_idname, icon="EXPORT")
        layout.prop(mine, "only_selected")
        layout.prop(mine, "on_save")
        layout.separator()
        layout.menu(OPENPLANE_MT_get.bl_idname, icon="IMPORT")
        if context.mode != "OBJECT":
            layout.label(text="Leave Edit Mode first (Tab)", icon="INFO")


class OpenPlanePreferences(bpy.types.AddonPreferences):
    bl_idname = __package__

    folder: bpy.props.StringProperty(name="OpenPlane's data folder", subtype="DIR_PATH", description="Only when OpenPlane keeps its data somewhere else")

    def draw(self, context):
        self.layout.prop(self, "folder")
        self.layout.label(text=f"Now: {os.path.dirname(folder('x'))}", translate=False)


def in_export_menu(self, _context):
    self.layout.operator(OPENPLANE_OT_send.bl_idname, text="To OpenPlane")


def in_import_menu(self, _context):
    self.layout.menu(OPENPLANE_MT_get.bl_idname, text="From OpenPlane")


CLASSES = (OpenPlanePreferences, OpenPlaneScene, OPENPLANE_OT_send, OPENPLANE_OT_get, OPENPLANE_MT_get, OPENPLANE_PT_panel)


def register():
    for c in CLASSES:
        bpy.utils.register_class(c)
    bpy.types.Scene.openplane = bpy.props.PointerProperty(type=OpenPlaneScene)
    bpy.types.TOPBAR_MT_file_export.append(in_export_menu)
    bpy.types.TOPBAR_MT_file_import.append(in_import_menu)
    bpy.app.handlers.save_post.append(after_saving)


def unregister():
    if after_saving in bpy.app.handlers.save_post:
        bpy.app.handlers.save_post.remove(after_saving)
    bpy.types.TOPBAR_MT_file_import.remove(in_import_menu)
    bpy.types.TOPBAR_MT_file_export.remove(in_export_menu)
    del bpy.types.Scene.openplane
    for c in reversed(CLASSES):
        bpy.utils.unregister_class(c)
