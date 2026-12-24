"""Tests of sketch cleanup and DXF reading on made-up parts. Run with: python -m unittest"""
import tempfile
import unittest
from pathlib import Path

import ezdxf
import numpy as np
from PIL import Image, ImageDraw
from skimage.measure import label

import sketch_common as sc
from cleanup import isolate_part, prepare, stretch


def bracket(marked=True, gap=0, scale=1):
    """A 900 x 600 plate with two holes, drawn as ink; marked adds what a shop writes on it."""
    image = Image.new("L", (1700, 1300), 255)
    draw = ImageDraw.Draw(image)
    draw.line([(400 + gap, 300), (1300, 300), (1300, 900), (400, 900), (400, 300)], fill=0, width=5)
    draw.ellipse((550, 550, 630, 630), outline=0, width=5)
    draw.ellipse((1050, 550, 1130, 630), outline=0, width=5)
    if marked:
        for line in ([(400, 930), (400, 1040)], [(1300, 930), (1300, 1040)], [(400, 1000), (1300, 1000)],
                     [(1330, 300), (1420, 300)], [(1330, 900), (1420, 900)], [(1390, 300), (1390, 900)],
                     [(1120, 560), (1240, 180)]):
            draw.line(line, fill=0, width=4)
        for place, text in (((780, 1030), "9.00"), ((1430, 580), "6.00"), ((1250, 130), "2X .81"),
                            ((760, 400), "1/4 HR")):
            draw.text(place, text, fill=0, font_size=60)
    if scale != 1:
        image = image.resize((round(1700 * scale), round(1300 * scale)))
    return sc.sketch_mask(image)


def holes(part):
    return label(~np.pad(part, 1), connectivity=1).max() - 1


def proportions(part):
    return sc.aspect(part)


class CleanupTests(unittest.TestCase):
    def assert_is_bracket(self, part):
        self.assertIsNotNone(part)
        self.assertEqual(2, holes(part))
        self.assertAlmostEqual(600 / 900, proportions(part), delta=0.03)

    def test_removes_dimensions_and_notes(self):
        self.assert_is_bracket(isolate_part(bracket()))

    def test_keeps_an_unmarked_sketch(self):
        self.assert_is_bracket(isolate_part(bracket(marked=False)))

    def test_bridges_a_gap_in_the_outline(self):
        self.assert_is_bracket(isolate_part(bracket(gap=18)))

    def test_works_at_other_scan_resolutions(self):
        for scale in (0.5, 2):
            with self.subTest(scale=scale):
                self.assert_is_bracket(isolate_part(bracket(scale=scale)))

    def test_leaves_the_sketch_alone_without_a_closed_outline(self):
        ink = np.zeros((600, 800), bool)
        ink[300:304, 100:700] = True
        self.assertIs(ink, prepare(ink, (10, 4)))

    def test_leaves_a_filled_silhouette_alone(self):
        ink = np.zeros((600, 800), bool)
        ink[100:500, 100:700] = True
        ink[250:350, 300:400] = False
        self.assertIs(ink, prepare(ink))

    def test_finds_the_part_not_a_slot_when_the_outline_has_a_gap(self):
        image = Image.new("L", (1700, 1300), 255)
        draw = ImageDraw.Draw(image)
        draw.line([(418, 300), (1300, 300), (1300, 900), (400, 900), (400, 300)], fill=0, width=5)
        draw.rounded_rectangle((600, 400, 1100, 600), radius=100, outline=0, width=5)
        part = isolate_part(sc.sketch_mask(image))
        self.assertEqual(1, holes(part))
        self.assertAlmostEqual(600 / 900, proportions(part), delta=0.03)

    def test_keeps_a_cutout_larger_than_the_material_around_it(self):
        image = Image.new("L", (1700, 1300), 255)
        draw = ImageDraw.Draw(image)
        draw.rectangle((400, 300, 1300, 900), outline=0, width=5)
        draw.rectangle((480, 380, 1220, 820), outline=0, width=5)
        part = isolate_part(sc.sketch_mask(image))
        self.assertEqual(1, holes(part))
        self.assertLess(part.mean(), 0.25)

    def test_gives_the_outline_of_a_thin_shape_not_a_center_line(self):
        image = Image.new("L", (1700, 1300), 255)
        ImageDraw.Draw(image).line([(400, 200), (500, 200), (500, 1000), (1300, 1000), (1300, 1100), (400, 1100),
                                    (400, 200)], fill=0, width=5)
        self.assertEqual(1, holes(prepare(sc.sketch_mask(image))))

    def test_stretches_to_the_size_in_either_orientation(self):
        part = np.ones((300, 600), bool)
        self.assertEqual((150, 600), stretch(part, (4, 1)).shape)
        self.assertEqual((150, 600), stretch(part, (1, 4)).shape)
        self.assertEqual((600, 150), stretch(part.T, (4, 1)).shape)

    def test_does_not_stretch_when_the_long_side_is_a_guess(self):
        self.assertEqual((580, 600), stretch(np.ones((580, 600), bool), (4, 1)).shape)
        self.assertEqual((300, 600), stretch(np.ones((300, 600), bool), (4, 4)).shape)


class ReadDxfTests(unittest.TestCase):
    def test_skips_marks_and_bend_lines(self):
        doc = ezdxf.new()
        model = doc.modelspace()
        model.add_line((0, 0), (4, 0), dxfattribs={"layer": "Cut"})
        for layer in ("BEND", "bend", "ETCH", "SCRIBE"):
            model.add_line((2, 0), (2, 3), dxfattribs={"layer": layer})
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder, "part.dxf")
            doc.saveas(path)
            self.assertEqual([[(0, 0), (4, 0)]], sc.read_dxf(path))


if __name__ == "__main__":
    unittest.main()
