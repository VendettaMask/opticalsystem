# Optional plotting is not used by these headless validation runs.
import sys, types
try:
    import matplotlib
except ModuleNotFoundError:
    for name in ("matplotlib", "matplotlib.axes", "matplotlib.figure", "matplotlib.pyplot"):
        sys.modules[name] = types.ModuleType(name)
    sys.modules["matplotlib.axes"].Axes = type("Axes", (), {})
    sys.modules["matplotlib.figure"].Figure = type("Figure", (), {})

import meep as mp
import numpy as np
assert mp.__version__ == "1.25.0"
V=mp.Vector3
f=1000/600
a=mp.Medium(epsilon=1.5)
b=mp.Medium(epsilon=2.3)
grid=mp.MaterialGrid(V(2,2,2),a,b,weights=np.array([0.,.5,.2,1.,.3,.1,.7,.9]),
                     do_averaging=False, beta=2.,eta=.4,damping=.12)
shapes=[mp.Block(center=V(.004,.002,.009),size=V(.092,.083,.055),material=grid)]
pulse=mp.GaussianSource(frequency=f,width=.149896229,cutoff=6)
src=mp.Source(pulse,component=mp.Ex,center=V(.007,-.008,-.043),amplitude=1.25)
sim=mp.Simulation(cell_size=V(.32,.32,.32),geometry=shapes,sources=[src],resolution=50,
    eps_averaging=False,Courant=.4,boundary_layers=[mp.PML(.04)])
center,size=V(.003,-.004,.067),V(.095,.09,0)
near=sim.add_near2far(f,0,1,mp.Near2FarRegion(center=center,size=size),decimation_factor=1)
flux=sim.add_flux(f,0,1,mp.FluxRegion(center=center,size=size),decimation_factor=1)
forces=[sim.add_force(f,0,1,mp.ForceRegion(center=center,size=size,direction=d)) for d in [mp.X,mp.Y,mp.Z]]
energy=sim.add_energy(f,0,1,mp.EnergyRegion(direction=mp.X,center=V(.002,-.004,.012),size=V(.104,.071,.053)),decimation_factor=1)
sim.run(mp.dft_ldos(f,0,1),until_after_sources=29.9792458)
def pair(x):return [x.real,x.imag]
def row(name, values):print(name,*map(float,values),sep=",")
row("surface",mp.get_fluxes(flux)+[mp.get_forces(t)[0] for t in forces])
row("density",list(sim.ldos_data)+pair(sim.ldos_Fdata[0])+pair(sim.ldos_Jdata[0]))
row("radiation",sum([pair(x) for x in sim.get_farfield(near,V(.25,-.123,1.35))],[]))
row("eps",sum([pair(sim.get_epsilon_point(p,f)) for p in [V(.02,.02,.005),V(-.04,0,.005),V(.02,0,.005)]],[]))
row("energy",mp.get_electric_energy(energy)+mp.get_magnetic_energy(energy)+mp.get_total_energy(energy))
row("steps",[sim.fields.t])
