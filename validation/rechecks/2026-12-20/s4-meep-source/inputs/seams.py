"""Read the real inverse dielectric tensor on the native Meep Yee lattice."""
import csv
from pathlib import Path
import meep as mp


def export(nm, n, writer):
    pillar, base = 5.854919556808243, 2.1282629695403115
    grid = n / 0.3
    # Small finite features away from the lattice origin. The third object
    # crosses the Y seam and the second crosses the X seam.
    post = mp.Medium(epsilon=pillar)
    glass = mp.Medium(epsilon=base)
    objects = [
        mp.Cylinder(radius=0.062, height=0.6, material=post),
        mp.Cylinder(radius=0.046, height=0.6, center=mp.Vector3(0.133, -0.053, 0), material=post),
        mp.Block(size=mp.Vector3(0.074, 0.086, 0.6),
                 center=mp.Vector3(-0.046, 0.121, 0), material=glass),
    ]
    sim = mp.Simulation(
        cell_size=mp.Vector3(0.3, 0.3, 2.4),
        resolution=grid, dimensions=3, eps_averaging=True,
        k_point=mp.Vector3(0, 500 / nm, 0), ensure_periodicity=True,
        geometry=[
            mp.Block(size=mp.Vector3(mp.inf, mp.inf, 0.3),
                     center=mp.Vector3(0, 0, -0.45), material=mp.Medium(epsilon=base)),
            *objects,
        ],
    )
    sim.init_sim()
    # An ivec denotes integer multiples of half a step. Reading the diagonal
    # at the E edge also gives the xy coupling at the preceding common vertex.
    for z in (-n, -n + 1, 0, n - 1, n):
        for y in range(-n // 2, n // 2):
            for x in range(-n // 2, n // 2):
                for axis, (component, direction) in enumerate(
                    [(mp.Ex, mp.X), (mp.Ey, mp.Y), (mp.Ez, mp.Z)]
                ):
                    # The native Yee cell owns its high face. Use its equivalent
                    # periodic site when the requested component is on the low face.
                    i, j = 2*x + int(axis == 0), 2*y + int(axis == 1)
                    p = mp.ivec(n if i == -n else i, n if j == -n else j, 2*z + int(axis == 2))
                    diag = sim.structure.get_chi1inv(component, direction, p).real
                    xy = sim.structure.get_chi1inv(component, mp.Y, p).real if axis == 0 else 0
                    assert 0 < diag <= 1.000000001, (x,y,z,axis,diag)
                    if x == y == 0 and z == 0:
                        assert abs(diag - 1/pillar) < 1e-12
                    if z == 0 and x == -n // 2 and y == -4:
                        assert abs(diag - 1/pillar) < 1e-12
                    writer.writerow((nm, n, z, y, x, axis, diag, xy))
    sim.reset_meep()


if __name__ == "__main__":
    mp.verbosity(0)
    with Path("seams.csv").open("w", newline="", encoding="utf-8") as f:
        writer = csv.writer(f, lineterminator="\n")
        writer.writerow(("nm", "cells", "z", "y", "x", "axis", "inverse", "xy"))
        for nm in (574,):
            for n in (24, 30):
                export(nm, n, writer)

