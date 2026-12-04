"""Independent controls for the saved version-2000 3D layout window fields."""
import struct
import unittest
from build_sequential_example_workspaces import layout_3d_settings, geometric_image_settings, surface_phase_settings, surface_shape_settings, grin_profile_settings
from build_sequential_example_workspaces import paraxial_gaussian_settings, fiber_coupling_settings


class LaserWindowSettingsTests(unittest.TestCase):
    def gaussian(self):
        b = bytearray(9224)
        struct.pack_into('<8i3d', b, 0, 2000, 520, 1, 2, 0, 3, 4, 1, 2.25, .005, -.872049)
        return b

    def fiber(self):
        b = bytearray(9224)
        struct.pack_into('<10i4d', b, 0, 2000, 461, 1, 2, 0, 2, 3, 4, 0, 0, .1, .1, .08, .08)
        return b

    def test_gaussian_waist_distance_units_axis_and_m2_remain_independent(self):
        result = paraxial_gaussian_settings(self.gaussian(), 10, 2)
        self.assertEqual(['3', '4', 'X', '2.25', '0.05', '-8.72049', '2'], [result[k] for k in
            ('WavelengthNumber', 'SurfaceIndex', 'Axis', 'MSquared', 'EmbeddedWaist', 'SurfaceOneToWaist', 'Configuration')])
        b = self.gaussian(); struct.pack_into('<i', b, 28, 0)
        self.assertEqual('Y', paraxial_gaussian_settings(b)['Axis'])

    def test_fiber_preserves_sample_order_and_both_real_mode_apertures(self):
        result = fiber_coupling_settings(self.fiber(), 2)
        self.assertEqual(['64', '3', '4', '0.1', '0.08', 'false', 'false', '2'], [result[k] for k in
            ('Sampling', 'WavelengthNumber', 'FieldNumber', 'SourceNA', 'ReceiverNA', 'IgnoreSource', 'Huygens', 'Configuration')])

    def test_unsupported_fiber_options_never_acquire_round_aligned_defaults(self):
        observed = self.fiber(); struct.pack_into('<i', observed, 132, 1)
        self.assertEqual('1', fiber_coupling_settings(observed)['_ImportedFiberOption132'])
        for offset, value in ((4, 462), (16, 1), (20, 0), (20, 6), (24, 0), (28, 0), (32, 1), (36, 1), (72, 1)):
            b = self.fiber(); struct.pack_into('<i', b, offset, value)
            with self.assertRaises(ValueError): fiber_coupling_settings(b)
        for offset, value in ((40, 0), (48, .2), (56, float('nan')), (64, .09)):
            b = self.fiber(); struct.pack_into('<d', b, offset, value)
            with self.assertRaises(ValueError): fiber_coupling_settings(b)

    def test_invalid_gaussian_version_selectors_waist_and_m2_fail(self):
        for offset, value in ((4, 521), (16, 1), (20, 0), (24, 0), (28, 2)):
            b = self.gaussian(); struct.pack_into('<i', b, offset, value)
            with self.assertRaises(ValueError): paraxial_gaussian_settings(b)
        for offset, value in ((32, .5), (40, 0), (40, -1), (48, float('inf'))):
            b = self.gaussian(); struct.pack_into('<d', b, offset, value)
            with self.assertRaises(ValueError): paraxial_gaussian_settings(b)


class GrinProfileSettingsTests(unittest.TestCase):
    def blob(self, axis=1, values=(1.4, 1.8, .25, .75, -.5, 2.5)):
        blob = bytearray(9224)
        struct.pack_into('<8i6d', blob, 0, 2000, 473, 0, 4, 0, 3, 2, axis, *values)
        return blob

    def test_cyclic_fixed_coordinates_units_and_independent_selectors(self):
        for axis, names in ((0, 'YZ'), (1, 'ZX'), (2, 'XY')):
            result = grin_profile_settings(self.blob(axis), 10, 2)
            self.assertEqual(['3', '2', 'XYZ'[axis], '2', '-5.0', '25.0', '1.4', '1.8'],
                             [result[k] for k in ('SurfaceIndex', 'WavelengthNumber', 'Axis', 'Configuration',
                                                 'MinimumCoordinate', 'MaximumCoordinate', 'MinimumIndex', 'MaximumIndex')])
            self.assertEqual(['2.5', '7.5'], [result['Fixed' + a] for a in names])
            self.assertNotIn('Fixed' + 'XYZ'[axis], result)

    def test_zero_limits_are_auto_and_current_is_preserved(self):
        result = grin_profile_settings(self.blob(values=(0, 0, 0, 0, 0, 1)))
        self.assertEqual('0.0', result['MinimumIndex']); self.assertEqual('0.0', result['MaximumIndex'])
        self.assertEqual('Current', result['Configuration'])

    def test_bad_schema_selectors_tail_and_ranges_are_rejected(self):
        for offset, value in ((0, 2001), (4, 472), (16, 1), (20, 0), (24, 0), (28, 3), (80, 1)):
            blob = self.blob(); struct.pack_into('<i', blob, offset, value)
            with self.assertRaises(ValueError): grin_profile_settings(blob)
        for values in ((0, 0, 0, 0, 1, 1), (2, 1, 0, 0, 0, 1), (0, 0, float('nan'), 0, 0, 1)):
            with self.assertRaises(ValueError): grin_profile_settings(self.blob(values=values))
        with self.assertRaises(ValueError): grin_profile_settings(b'')
        with self.assertRaises(ValueError): grin_profile_settings(self.blob(), 0)
        with self.assertRaises(ValueError): grin_profile_settings(self.blob(), 1, -1)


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


class SurfacePhaseSettingsTests(unittest.TestCase):
    def blob(self, surface=2, wave=1, sampling=2, display=3):
        blob = bytearray(9224)
        struct.pack_into('<9i', blob, 0, 2000, 381, 0, 1, 0, wave, surface, sampling, display)
        return blob

    def test_actual_saved_header_fields_and_all_supported_displays(self):
        for mode, name in ((0, '表面'), (1, '等高线'), (2, '灰度'), (3, '反相灰度'), (4, '伪彩色')):
            settings = surface_phase_settings(self.blob(surface=4, wave=2, sampling=5, display=mode))
            self.assertEqual(['4', '2', '513', name, '无', 'false'],
                             [settings[k] for k in ('SurfaceIndex', 'WavelengthNumber', 'Sampling', 'DisplayAs', 'Remove', 'OffAxisCoordinates')])

    def test_grid_indices_are_not_replaced_by_the_current_default(self):
        for sampling, count in ((1, 33), (2, 65), (3, 129), (4, 257), (5, 513)):
            self.assertEqual(str(count), surface_phase_settings(self.blob(sampling=sampling))['Sampling'])

    def test_unknown_schema_invalid_selectors_and_oversize_grid_are_rejected(self):
        for blob in (b'', self.blob(surface=0), self.blob(wave=0), self.blob(sampling=0), self.blob(sampling=6), self.blob(display=5)):
            with self.assertRaises(ValueError): surface_phase_settings(blob)
        for offset, value in ((0, 2001), (4, 380), (16, 1), (36, 1), (40, 1), (44, 1), (48, 1), (52, 1), (112, 1)):
            blob = self.blob(); struct.pack_into('<i', blob, offset, value)
            with self.assertRaises(ValueError): surface_phase_settings(blob)


class SurfaceShapeSettingsTests(unittest.TestCase):
    def blob(self, kind=380, data=0, surface=3, sampling=2, display=4):
        blob = bytearray(9224)
        struct.pack_into('<9i', blob, 0, 2000, kind, 0, 1, 0, data, surface, sampling, display)
        return blob

    def test_saved_sag_grid_and_display_are_restored(self):
        for mode, name in ((0, '表面'), (1, '等高线'), (2, '灰度'), (3, '反相灰度'), (4, '伪彩色')):
            settings = surface_shape_settings(self.blob(sampling=4, display=mode))
            self.assertEqual(['3', '257', name, '无', 'false'], [settings[k] for k in ('SurfaceIndex', 'Sampling', 'DisplayAs', 'Remove', 'OffAxisCoordinates')])
            self.assertNotIn('Orientation', settings)

    def test_curvature_uses_its_own_recorded_orientation(self):
        for mode, name in ((0, '子午'), (1, '弧矢'), (2, 'X'), (3, 'Y')):
            self.assertEqual(name, surface_shape_settings(self.blob(kind=384, data=mode))['Orientation'])

    def test_saved_window_configuration_is_independent_of_surface_and_active_configuration(self):
        self.assertEqual('Current', surface_shape_settings(self.blob())['Configuration'])
        self.assertEqual('2', surface_shape_settings(self.blob(surface=2), 2)['Configuration'])
        self.assertEqual('1', surface_shape_settings(self.blob(surface=3), 1)['Configuration'])
        with self.assertRaises(ValueError): surface_shape_settings(self.blob(), -1)

    def test_unknown_options_are_not_replaced_with_defaults(self):
        for blob in (b'', self.blob(kind=381), self.blob(data=1), self.blob(surface=0), self.blob(sampling=5), self.blob(display=5), self.blob(kind=384, data=4)):
            with self.assertRaises(ValueError): surface_shape_settings(blob)
        for offset, value in ((0, 2001), (16, 1), (36, 1), (40, 1), (112, 1)):
            blob = self.blob(); struct.pack_into('<i', blob, offset, value)
            with self.assertRaises(ValueError): surface_shape_settings(blob)


if __name__ == '__main__':
    unittest.main()
