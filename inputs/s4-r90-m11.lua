local eps = {
[565]={Titania={5.8827738164910262,7.6353259205354862e-06},Silica={2.1292763134374733,0}},
[566]={Titania={5.8795895653329895,7.5952643675132198e-06},Silica={2.1291612361076853,0}},
[567]={Titania={5.8764281917282091,7.5556217153774068e-06},Silica={2.1290467903811576,0}},
[568]={Titania={5.8732894575142058,7.5163916612000419e-06},Silica={2.1289329716028158,0}},
[569]={Titania={5.8701731278775231,7.477568024039306e-06},Silica={2.1288197751607618,0}},
[570]={Titania={5.8670789712932656,7.4391447420697349e-06},Silica={2.1287071964857907,0}},
[571]={Titania={5.8640067594659904,7.401115869791715e-06},Silica={2.1285952310509115,0}},
[572]={Titania={5.860956267271888,7.3634755753176559e-06},Silica={2.1284838743708794,0}},
[573]={Titania={5.8579272727022635,7.3262181377325102e-06},Silica={2.1283731220017277,0}},
[574]={Titania={5.8549195568082428,7.2893379445262618e-06},Silica={2.1282629695403115,0}},
[575]={Titania={5.8519329036466914,7.2528294890961763e-06},Silica={2.128153412623853,0}},
[576]={Titania={5.8489671002273189,7.2166873683165919e-06},Silica={2.1280444469294961,0}},
[577]={Titania={5.8460219364609163,7.180906280174189e-06},Silica={2.1279360681738648,0}},
[578]={Titania={5.8430972051087258,7.1454810214667153e-06},Silica={2.127828272112628,0}},
[579]={Titania={5.8401927017328905,7.1104064855632314e-06},Silica={2.1277210545400691,0}},
}
for _,nm in ipairs({565,566,567,568,569,570,571,572,573,574,575,576,577,578,579}) do
local S=S4.NewSimulation()
S:SetLattice({0.3,0},{0,0.3})
S:SetLatticeTruncation('Parallelogramic')
S:SetNumG(529)
S:AddMaterial('air',{1,0})
S:AddMaterial('Titania',eps[nm].Titania)
S:AddMaterial('Silica',eps[nm].Silica)
S:AddLayer('top',0,'air')
S:AddLayer('L0',0.6,'air')
S:SetLayerPatternCircle('L0','Titania',{0,0},0.09)
S:AddLayer('base',0.3,'Silica')
S:AddLayer('bottom',0,'air')
S:SetFrequency(1000/nm)
local function power(s,p)
  S:SetExcitationPlanewave({30,90},{s,0},{p,0})
  local inc,back=S:GetPowerFlux('top',0)
  local out=S:GetPowerFlux('bottom',0)
  return out/inc,-back/inc
end
local tx,rx=power(0,1)
local ty,ry=power(1,0)
assert(S:GetNumG()==529,'unexpected basis size')
io.write(string.format('%.9g,%.17g,%.17g,%.17g,%.17g\n',nm,tx,rx,ty,ry))
end
