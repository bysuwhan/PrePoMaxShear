"""uv run scripts/ProjectMode.Mcp.py <upstream build with Python> <A001>"""
from contextlib import contextmanager
import json
from pathlib import Path
import secrets
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "APIs/Python/Test_Scripts"))
from Test_Mcp_Workflow import ChildSession, wait_until_idle


@contextmanager
def app(build, settings):
    session = ChildSession(executable=str(build / "PrePoMax.com"), settings=settings)
    try:
        session.wait_until_listening()
        endpoint = session.endpoint()
        wait_until_idle(endpoint)

        def run(source):
            result = endpoint.json_tool("run_python", {"source": source, "timeout": 160})
            assert not result.get("failed") and not result.get("running"), result

        yield run, endpoint
    finally:
        session.close()


def exercise(directory, upstream, frame):
    fork = ROOT / "PrePoMax/bin/x64/Debug"
    settings = directory / "settings.json"
    config = json.loads((fork / "settings.json").read_text(encoding="utf-8-sig"))
    config.setdefault("Automation", {}).update(accessToken=secrets.token_urlsafe(32), isReadOnly=False)
    config.setdefault("General", {}).update(openLastFile=False, saveResultsInPmx=True)
    settings.write_text(json.dumps(config), encoding="utf-8")
    model = ROOT / "ref/mrs15_ori/SHEAR_SIM.pmx"
    plain = directory / "converted.pmx"
    single = directory / "single.pmx"
    with app(fork, settings) as (run, endpoint):
        run(f"pmx.open({str(model)!r}, discard_changes=True)")
        run("pmx.jobs.add('Temporary', fem_solver='OpenRadioss')\nassert pmx.project_mode == 'PMXSH'")
        endpoint.failing_python("pmx.set_project_mode('PMX')")
        run("pmx.jobs.remove(['Temporary'])\npmx.set_project_mode('PMX')")
        run(f"pmx.save({str(plain)!r})")
        print("Removed OR job and returned to PMX")
        run("pmx.new_model('ThreeD','MM_TON_S_C',discard_changes=True)")
        run(f"pmx.results.open({str(frame)!r})")
        run("assert pmx.project_mode == 'PMX'\npmx.result_views.duplicate('extra')\nassert pmx.project_mode == 'PMXSH'")
        endpoint.failing_python("pmx.set_project_mode('PMX')")
        run("pmx.result_views.delete()\npmx.set_project_mode('PMX')")
        run(f"pmx.save({str(single)!r})")
        run(f"pmx.open({str(single)!r}, discard_changes=True)")
        run("assert pmx.project_mode == 'PMX'\npmx.view.set_result_field('PLASTIC_STRAIN','PEEQ')")
        print("Single result reopened in fork")
    with app(upstream, settings) as (run, endpoint):
        run(f"pmx.open({str(plain)!r}, discard_changes=True)")
        run("assert 'Step-1' in list(pmx.model.steps.get_names())")
        print("Upstream opened converted model")
        run(f"pmx.open({str(single)!r}, discard_changes=True)")
        run("assert pmx.results.get_names()\npmx.view.set_result_field('PLASTIC_STRAIN','PEEQ')\npmx.view.set_result_field('DISP','U1')")
        print("Upstream opened single result with PEEQ and displacement")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as temp:
        exercise(Path(temp), Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve())
