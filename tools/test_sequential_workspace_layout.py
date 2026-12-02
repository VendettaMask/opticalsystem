"""Independent controls for the saved version-2000 3D layout window fields."""
import struct
import unittest
from build_sequential_example_workspaces import layout_3d_settings


class LayoutSettingsTests(unittest.TestCase):
    def blob(self, choice=0, offsets=(0, 25, 0)):
        blob = bytearray(1400)
        struct.pack_into('<2i', blob, 0, 2000, 303)
        struct.pack_into('<3d', blob, 112, *offsets)
        struct.pack_into('<H', blob, 1356 + choice * 2, 1)
        return blob

    def test_all_offsets_and_units_are_not_guessed_from_geometry(self):
        settings = layout_3d_settings(self.blob(offsets=(-3.25, 25, 1.5)), 5)
        self.assertEqual('All', settings['Configuration'])
        self.assertEqual('Overlay', settings['ConfigurationArrangement'])
        self.assertEqual(['-3.25', '25', '1.5'], [settings['ConfigurationOffset'+axis] for axis in 'XYZ'])

    def test_current_and_each_individual_selection(self):
        for choice, expected in [(1, 'Current'), (2, '1'), (3, '2'), (6, '5')]:
            self.assertEqual(expected, layout_3d_settings(self.blob(choice), 5)['Configuration'])

    def test_subset_is_not_silently_changed_to_all(self):
        blob = self.blob(2)
        struct.pack_into('<H', blob, 1356 + 3 * 2, 1)
        with self.assertRaises(ValueError):
            layout_3d_settings(blob, 5)

    def test_empty_or_invalid_selection_and_nonfinite_offsets_are_rejected(self):
        blob = self.blob()
        struct.pack_into('<H', blob, 1356, 0)
        with self.assertRaises(ValueError): layout_3d_settings(blob, 5)
        blob = self.blob()
        struct.pack_into('<H', blob, 1356, 2)
        with self.assertRaises(ValueError): layout_3d_settings(blob, 5)
        with self.assertRaises(ValueError): layout_3d_settings(self.blob(offsets=(0, float('inf'), 0)), 5)


if __name__ == '__main__':
    unittest.main()
