"""Exercise the same reload command through the headless application and MCP."""
import json
from pathlib import Path
import secrets
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
TESTS = ROOT / "APIs/Python/Test_Scripts"
sys.path.insert(0, str(TESTS))
from Test_Mcp_Workflow import ChildSession, wait_until_idle


def exercise(session):
    session.wait_until_listening()
    endpoint = session.endpoint()
    wait_until_idle(endpoint)

    def run(source):
        result = endpoint.json_tool("run_python", {"source": source, "timeout": 120})
        assert not result.get("failed") and not result.get("running"), result

    revision = Path(session.directory) / "revision.stl"
    cube = (TESTS / "Models/cube.stl").read_text()
    revision.write_text(cube.replace("vertex 1 ", "vertex 1.02 "))
    run("""
part = list(pmx.model.geometry.parts)[0]
name = part.name
sel = pmx.create.selection_by_ids('geometry', 'parts', 'parts', [part.id])
pmx.model.mesh.setup_items.add_meshing_parameters('Size', sel, relative_size=False, max_size=0.25, min_size=0.05)
bottom = pmx.create.selection_by_pick('geometry', 'geometry', [0.5, 0.5, 0], 'GeometrySurface', direction=[0,0,1])
pmx.model.mesh.setup_items.add_local_mesh_size('Bottom', bottom, element_size=0.18)
assert not any(pmx.model.mesh.generate(name).values())
step = pmx.model.steps.add_static('TestStep')
for face in range(1, 7):
    region = pmx.create.selection_by_ids('femodel', 'geometry', 'surfaces', {1: [face]})
    step.bcs.add_fixed('Fixed-' + str(face), region)
top = pmx.create.selection_by_pick('femodel', 'geometry', [0.5, 0.5, 1], 'GeometrySurface', direction=[0,0,-1])
step.bcs.add_fixed('Picked', top)
pressure = pmx.create.selection_by_pick('femodel', 'surfaces', [0.5, 0.5, 1], 'GeometrySurface', direction=[0,0,-1])
step.loads.add_pressure('TopLoad', pressure, 2.5)
""")
    incompatible = TESTS / "Models/open_shell.stl"
    endpoint.failing_python(f"pmx.reload_geometry({str(incompatible)!r})")
    run("assert len(list(pmx.model.steps['TestStep'].bcs)) == 7")
    run(f"pmx.reload_geometry({str(revision)!r})")
    run("""
assert list(pmx.model.geometry.parts)[0].name == name
assert 'Size' in pmx.model.mesh.setup_items.get_names()
assert list(pmx.model.mesh.setup_items['Bottom'].get_geometry_ids())
assert not any(pmx.model.mesh.generate(name).values())
load = pmx.model.steps['TestStep'].loads['TopLoad']
assert abs(pmx.model.surfaces[load.region_name].area - 1.02) < 1e-5
for bc in pmx.model.steps['TestStep'].bcs:
    assert list(pmx.model.node_sets[bc.region_name].get_node_ids()), bc.name
""")
    print("STL revision and six fixed regions passed.")
    # Replace the top face with four sloping faces. Its original selection must stay empty.
    split = Path(session.directory) / "split.stl"
    corners = ["0 0 1", "1 0 1", "1 1 1", "0 1 1"]
    roof = []
    for i, corner in enumerate(corners):
        roof.extend(["  facet normal 0 0 0", "    outer loop", "      vertex " + corner,
                     "      vertex " + corners[(i + 1) % 4], "      vertex 0.5 0.5 1.25",
                     "    endloop", "  endfacet"])
    lines = cube.splitlines()
    split.write_text("\n".join(lines[:15] + roof + lines[29:]) + "\n")
    run(f"pmx.reload_geometry({str(split)!r})")
    saved = Path(session.directory) / "reloaded.pmxor"
    run("assert pmx.project_mode == 'PMXOR'")
    run(f"pmx.save({str(saved)!r})")
    run(f"pmx.open({str(saved)!r}, discard_changes=True)")
    run("""
name = list(pmx.model.geometry.parts)[0].name
assert not any(pmx.model.mesh.generate(name).values())
load = pmx.model.steps['TestStep'].loads['TopLoad']
assert not list(pmx.model.surfaces[load.region_name].get_face_ids())
regions = {bc.name: list(pmx.model.node_sets[bc.region_name].get_node_ids()) for bc in pmx.model.steps['TestStep'].bcs}
assert len(regions) == 7 and not regions["Picked"] and sum(not nodes for nodes in regions.values()) == 2, {key: len(nodes) for key, nodes in regions.items()}
""")
    print("Removed face and PMXOR round trip passed.")
    bracket = TESTS / "Models/L_bracket_r.step"
    run(f"pmx.new_model('ThreeD', 'MM_TON_S_C', discard_changes=True)\npmx.import_file({str(bracket)!r})")
    run(f"pmx.reload_geometry({str(bracket)!r})")
    print("STEP reload passed.")


if __name__ == "__main__":
    build = ROOT / "PrePoMax/bin/x64/Debug"
    with tempfile.TemporaryDirectory() as temp:
        path = Path(temp) / "settings.json"
        settings = json.loads((build / "settings.json").read_text(encoding="utf-8-sig"))
        settings.setdefault("Automation", {}).update(accessToken=secrets.token_urlsafe(32), isReadOnly=False)
        settings.setdefault("General", {})["openLastFile"] = False
        path.write_text(json.dumps(settings), encoding="utf-8")
        session = ChildSession(model=str(TESTS / "Models/cube.stl"), executable=str(build / "PrePoMax.com"), settings=path)
        try:
            exercise(session)
        except Exception:
            print((Path(session.directory) / "child.log").read_text(errors="replace")[-450:])
            raise
        finally:
            session.close()
