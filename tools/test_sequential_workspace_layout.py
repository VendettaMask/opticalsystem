"""Independent controls for the saved version-2000 3D layout window fields."""
import struct
import unittest
from build_sequential_example_workspaces import layout_3d_settings, geometric_image_settings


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


class GeometricImageSettingsTests(unittest.TestCase):
    def blob(self, display=4, field=1e-6, width=45):
        blob = bytearray(9224)
        struct.pack_into('<20i', blob, 0, 2000, 420, 0, 2, 0, -1, 0, 100, display, 20, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0)
        struct.pack_into('<4d', blob, 80, field, width, 0, 1)
        source = 'LETTERF.IMA\0'.encode('utf-16le')
        blob[112:112+len(source)] = source
        return blob

    def test_modes_units_and_independent_selectors(self):
        for mode, expected in ((3, 'GrayScale'), (4, 'FalseColor'), (6, 'SpotDiagram')):
            blob = self.blob(mode, field=2, width=5)
            struct.pack_into('<i', blob, 20, 3)
            struct.pack_into('<i', blob, 24, 2)
            struct.pack_into('<i', blob, 40, 4)
            settings = geometric_image_settings(blob, 10, False)
            self.assertEqual(expected, settings['DisplayAs'])
            self.assertEqual(['20.0', '50.0', '3', '2', '4'], [settings[k] for k in ('FieldHeight', 'DetectorWidthMm', 'SurfaceNumber', 'WavelengthNumber', 'FieldNumber')])
            self.assertEqual('2.0', geometric_image_settings(blob, 10, True)['FieldHeight'])

    def test_point_source_remains_zero(self):
        self.assertEqual('0.0', geometric_image_settings(self.blob(field=0), 1, True)['FieldHeight'])

    def test_unsupported_native_options_do_not_gain_direct_trace_defaults(self):
        blob = self.blob()
        struct.pack_into('<i', blob, 56, 1)  # Polarized native calculation is outside this reader subset.
        self.assertEqual('0', geometric_image_settings(blob, 1, True)['DetectorPixels'])
        self.assertEqual('true', geometric_image_settings(blob, 1, True)['_ImportedGeometricImageSettingsUnsupported'])

    def test_bad_schema_or_nonfinite_dimensions_fail(self):
        for blob in (b'', self.blob(field=float('nan')), self.blob(width=-1)):
            with self.assertRaises(ValueError): geometric_image_settings(blob, 1, True)


if __name__ == '__main__':
    unittest.main()
