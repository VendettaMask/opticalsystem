"""Read the real inverse dielectric tensor on the native Meep Yee lattice."""
import csv
from pathlib import Path
import meep as mp

# Radius in micrometres and real permittivities at the selected wavelength.
# Conductivity does not enter the static inverse susceptibility.
materials = {
    568: (0.095, 5.873289457514206, 2.128932971602816),
    573: (0.090, 5.8579272727022635, 2.1283731220017277),
    574: (0.090, 5.854919556808243, 2.1282629695403115),
}


def export(nm, n, writer):
    radius, pillar, base = materials[nm]
    grid = n / 0.3
    sim = mp.Simulation(
        cell_size=mp.Vector3(0.3, 0.3, 2.4),
        resolution=grid, dimensions=3, eps_averaging=True,
        geometry=[
            mp.Block(size=mp.Vector3(mp.inf, mp.inf, 0.3),
                     center=mp.Vector3(0, 0, -0.45), material=mp.Medium(epsilon=base)),
            mp.Cylinder(radius=radius, height=0.6, material=mp.Medium(epsilon=pillar)),
        ],
    )
    sim.init_sim()
    # An ivec denotes integer multiples of half a step. Reading the diagonal
    # at the E edge also gives the xy coupling at the preceding common vertex.
    for z in (-n, -n + 1, 0, n - 1, n):
        for y in range(n // 2):
            for x in range(n // 2):
                for axis, (component, direction) in enumerate(
                    [(mp.Ex, mp.X), (mp.Ey, mp.Y), (mp.Ez, mp.Z)]
                ):
                    p = mp.ivec(2*x + int(axis == 0), 2*y + int(axis == 1), 2*z + int(axis == 2))
                    diag = sim.structure.get_chi1inv(component, direction, p).real
                    xy = sim.structure.get_chi1inv(component, mp.Y, p).real if axis == 0 else 0
                    if x == y == 0 and z == 0:
                        assert abs(diag - 1/pillar) < 1e-12
                    writer.writerow((nm, n, z, y, x, axis, diag, xy))
    sim.reset_meep()


if __name__ == "__main__":
    mp.verbosity(0)
    with Path("meep-yee.csv").open("w", newline="", encoding="utf-8") as f:
        writer = csv.writer(f, lineterminator="\n")
        writer.writerow(("nm", "cells", "z", "y", "x", "axis", "inverse", "xy"))
        for nm in materials:
            for n in (15, 18, 24, 30, 36, 40):
                export(nm, n, writer)

