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
assert mp.__version__=="1.25.0"
V=mp.Vector3
src=mp.Source(mp.ContinuousSource(frequency=1000/600,width=0),component=mp.Ex,
              center=V(.007,-.008,-.023),amplitude=1.25)
block=mp.Block(center=V(0,0,.013), size=V(.042,.036,.030), material=mp.Medium(epsilon=2.25))
sim=mp.Simulation(cell_size=V(.2,.2,.2),resolution=50,Courant=.4,sources=[src],
    eps_averaging=False,force_complex_fields=True,boundary_layers=[mp.PML(.04)],geometry=[block])
sim.init_sim()
freq=sim.solve_eigfreq(tol=1e-7,maxiters=3,cwtol=1e-10,cwmaxiters=1000,L=4)
print("frequency", freq.real,freq.imag,sep=",")
for name,component in zip(["Ex","Ey","Ez","Hx","Hy","Hz"],[mp.Ex,mp.Ey,mp.Ez,mp.Hx,mp.Hy,mp.Hz]):
    print(name,*[v for p in [V(-.04,0,.02),V(0,0,.02),V(.02,-.02,.02)]
       for z in [sim.get_field_point(component,p)] for v in (z.real,z.imag)],sep=",")
