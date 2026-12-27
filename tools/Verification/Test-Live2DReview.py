"""Deterministic tests for optional Live2D authoring checks. No art archive or SDK needed."""
import copy
from pathlib import Path
import re
import unittest

import numpy as np

from Live2DReview import review, topology, tracks_for
from PortraitFrames import frame_numbers


class WorkflowChecks(unittest.TestCase):
    def test_project_workflow(self):
        root = Path(__file__).resolve().parents[2]
        skill = root / ".codex/skills/aura-create-live2d"
        entry = (skill / "SKILL.md").read_text(encoding="utf-8")
        self.assertIn("$aura-create-live2d", (skill / "agents/openai.yaml").read_text(encoding="utf-8"))
        topics = set(re.findall(r"\]\((references/[^)#]+\.md)", entry))
        self.assertTrue(topics)
        self.assertEqual(topics, {p.relative_to(skill).as_posix() for p in (skill / "references").glob("*.md")})
        workflow = (skill / "references/review-workflow.md").read_text(encoding="utf-8")
        for script in ("Live2DReview.py", "PortraitFrames.py"):
            self.assertIn("tools/Verification/" + script, workflow)
            self.assertTrue((root / "tools/Verification" / script).is_file())


class Clip:
    version = "test"
    files = {}
    canvas = [128, 64]
    fps = 2
    count = 4
    tracks = ["Reach"]
    labels = ["Sleeve"]
    drawables = ["Arm"]
    flags = np.array([0])
    rest = np.array([[0., 0.], [10., 0.], [0., 10.]])
    positions = [rest]
    faces = [np.array([[0, 2, 1]])]  # clockwise at rest
    uv = [rest / 10]

    def __init__(self, heights=(10, 10, 10, 10, 10)):
        self.heights = heights
        self.colors = np.zeros((1, 4))
        self.opacity = np.ones(1)
        self.order = np.zeros(1, dtype=int)

    def pose(self, frame):
        xy = self.rest.copy()
        xy[2, 1] = self.heights[frame]
        return xy


class MeshChecks(unittest.TestCase):
    def test_static_defects(self):
        mesh = Clip()
        faces = np.array([[0, 1, 2], [2, 1, 0], [1, 2, 2]])
        issues = topology(mesh.rest, mesh.uv[0], faces)
        self.assertEqual(issues["duplicateFaces"], 1)
        self.assertEqual(issues["degenerateFaces"], 1)
        self.assertGreater(issues["nonManifoldEdges"], 0)
        with self.assertRaises(ValueError):
            topology(mesh.rest, mesh.uv[0], np.array([[0, 1, 3]]))

    def test_inversion_and_recovery(self):
        result = review(Clip((10, 0, -4, 10, 10)), .05)
        event = result["events"]["nonPositiveArea"]
        self.assertEqual([event[k] for k in ("first", "worst", "recovered")], [1, 2, 3])
        self.assertEqual(result["inspect"][0]["nonPositiveFrames"], 2)
        self.assertEqual(result["failures"], ["nonPositiveArea"])

    def test_zero_area_counts_even_when_not_negative(self):
        result = review(Clip((10, 0, 10, 10, 10)), .05)
        self.assertEqual(result["events"]["nonPositiveArea"]["ratio"], 0)

    def test_warning_not_failure_for_compressed_blink(self):
        result = review(Clip((10, .1, 10, 10, 10)), .05)
        self.assertEqual(result["events"]["compression"]["worst"], 1)
        self.assertEqual(result["failures"], [])

    def test_last_key_is_sampled_but_never_a_movie_frame(self):
        result = review(Clip((10, 10, 10, 10, 11)), .05)
        self.assertIn("loop", result["failures"])
        self.assertEqual(result["events"]["largestStepPx"]["worst"], 4)
        self.assertNotIn(4, result["inspectionFrames"])

    def test_baseline_requires_same_topology(self):
        other = Clip()
        other.faces = [np.array([[0, 1, 2]])]
        with self.assertRaisesRegex(ValueError, "Topology"):
            review(Clip(), .05, other)

    def test_closing_color_jump(self):
        class Flash(Clip):
            def pose(self, frame):
                if frame == self.count:
                    self.colors[0, 2] = 1.
                return super().pose(frame)

        result = review(Flash(), .05)
        self.assertEqual(result["loop"]["screen"], 1)
        self.assertEqual(result["failures"], ["loop"])

    def test_migration_does_not_select_rounding_noise(self):
        small = 10.00001
        candidate = Clip((10, small, 10.2, small, 10))
        comparison = review(candidate, .05, Clip())["comparison"]
        event = comparison["differences"]["vertexAxisPx"]
        self.assertEqual([event[k] for k in ("first", "worst", "recovered")], [2, 2, 3])
        candidate.heights = (10, small, small, small, 10)
        comparison = review(candidate, .05, Clip())["comparison"]
        self.assertAlmostEqual(comparison["maxima"]["vertexAxisPx"], .00001)
        self.assertFalse(comparison["differences"])

    def test_equivalent_and_changed_export(self):
        self.assertEqual(review(Clip(), .05, Clip())["failures"], [])
        candidate = Clip((10, 10, 11, 10, 10))
        candidate.flags = np.array([1])
        candidate.tracks = []
        result = review(candidate, .05, Clip())
        self.assertEqual(set(result["failures"]), {"vertexAxisPx", "absentTracks", "changedBlendFlags"})
        self.assertEqual(result["comparison"]["differences"]["vertexAxisPx"]["worst"], 2)

    def test_refuse_unsupported_curve_or_duplicate(self):
        motion = {"Meta": {"Duration": 2, "Fps": 2, "Loop": True, "CurveCount": 1},
                  "Curves": [{"Target": "Parameter", "Id": "Reach", "Segments": [0, 0, 0, 2, 0]}]}
        self.assertEqual(tracks_for(motion, ["Reach"])[0], 4)
        for change in ([0, 0, 1, 2, 0], [0, 0, 0, 1, 0], [0, 0, 0, 2, float("nan")]):
            bad = copy.deepcopy(motion)
            bad["Curves"][0]["Segments"] = change
            with self.assertRaises(ValueError):
                tracks_for(bad, ["Reach"])
        motion["Curves"] *= 2
        with self.assertRaises(ValueError):
            tracks_for(motion, ["Reach"])


class FrameChecks(unittest.TestCase):
    def test_invalid_rate(self):
        for rate in ("0/0", "0/1", "-1/2"):
            stream = {"avg_frame_rate": rate, "r_frame_rate": rate, "width": 128, "height": 64, "nb_frames": "4"}
            with self.assertRaisesRegex(ValueError, "frame rate"):
                frame_numbers(review(Clip(), .05), {"streams": [stream]}, [])

    def test_correspondence(self):
        report = review(Clip(), .05)
        meta = {"streams": [{"avg_frame_rate": "2/1", "r_frame_rate": "2/1", "width": 128,
                             "height": 64, "nb_frames": "4"}],
                "frames": [{"best_effort_timestamp_time": i / 2} for i in range(4)]}
        self.assertEqual(frame_numbers(report, meta, [0]), [0, 1, 3])
        with self.assertRaises(ValueError):
            frame_numbers(report, meta, [4])
        meta["frames"][2]["best_effort_timestamp_time"] = 1.01
        with self.assertRaisesRegex(ValueError, "shifted"):
            frame_numbers(report, meta, [])


if __name__ == "__main__":
    unittest.main()
