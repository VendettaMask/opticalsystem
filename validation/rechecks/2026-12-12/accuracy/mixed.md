# 混合模式原件与编辑后整机复测

两列分别列出像面位置差（mm）、方向余弦向量差、光程差（mm）。限值依次为 1e-7、1e-9、1e-7。每条光线还须命中状态一致，每个文件至少有一条双方命中，保存重开和内嵌源重建都要还原追迹结果与各配置三维顶点。

使用 [原始及编辑后 Zemax 捕获](../../2026-11-29/mixed-ports/README.md)。三维顶点检查只衡量本地往返一致性。详见 [逐文件汇总](mixed-summary.json)、[原件](mixed.json)、[编辑后](mixed-edited.json)。

| 文件 | 原／改光线数 | 原件三项最大误差 | 编辑重开三项最大误差 | 结论 |
|---|---:|---|---|---|
| Diffractives/Binary 2.zmx | 30 / 30 | 2.28878e-15 / 3.33229e-16 / 2.84217e-14 | 5.0634e-15 / 4.44956e-16 / 4.26326e-14 | 通过 |
| Diffractives/Diffraction grating lens with hole.zmx | 15 / 15 | 7.27344e-15 / 4.46158e-16 / 4.26326e-14 | 7.1089e-15 / 2.23799e-16 / 2.84217e-14 | 通过 |
| Diffractives/Diffraction grating multiple orders MC model.zmx | 75 / 75 | 3.55611e-14 / 4.96616e-16 / 4.26326e-14 | 1.42178e-14 / 3.43335e-16 / 4.26326e-14 | 通过 |
| Diffractives/Diffraction Grating.zmx | 15 / 15 | 3.55445e-15 / 1.14452e-16 / 8.52651e-14 | 3.55445e-15 / 1.14452e-16 / 8.52651e-14 | 通过 |
| Fibers/Beam delivery system.zmx | 5 / 5 | 4.09717e-09 / 3.98403e-11 / 9.39605e-09 | 4.0297e-09 / 3.93927e-11 / 9.44743e-09 | 通过 |
| Fibers/Core clad fiber.zmx | 15 / 15 | 5.61733e-15 / 3.90617e-16 / 2.84217e-14 | 5.61733e-15 / 3.90617e-16 / 2.84217e-14 | 通过 |
| Fibers/Glass rods.zmx | 10 / 10 | 1.62059e-14 / 1.56819e-15 / 0 | 1.62059e-14 / 1.56819e-15 / 0 | 通过 |
| Fresnel Lenses/Fresnel lens cylinder structure.zmx | 5 / 5 | 3.21521e-13 / 3.95846e-15 / 3.12639e-12 | 3.21521e-13 / 3.95846e-15 / 3.12639e-12 | 通过 |
| Fresnel Lenses/Fresnel lens from table.zmx | 5 / 5 | 4.18953e-15 / 2.23126e-16 / 2.84217e-14 | 7.27344e-15 / 3.33139e-16 / 1.13687e-13 | 通过 |
| Fresnel Lenses/Fresnel lens ideal.zmx | 5 / 5 | 7.16072e-15 / 2.26021e-16 / 2.84217e-14 | 1.83103e-15 / 3.388e-16 / 4.26326e-14 | 通过 |
| Fresnel Lenses/Fresnel lens radial structure.zmx | 5 / 5 | 7.22925e-15 / 1.11509e-16 / 1.42109e-14 | 1.24662e-14 / 1.39168e-16 / 1.42109e-14 | 通过 |
| Fresnel Lenses/Fresnel lens unfaceted table.ZMX | 5 / 5 | 1.11272e-14 / 7.65672e-16 / 2.13163e-14 | 2.60814e-14 / 1.75148e-15 / 7.10543e-15 | 通过 |
| Miscellaneous/Cylinder lens.zmx | 5 / 5 | 2.86882e-13 / 2.80867e-15 / 5.32907e-13 | 2.86882e-13 / 2.80867e-15 / 5.32907e-13 | 通过 |
| Miscellaneous/Demo 1.zmx | 7 / 5 | 1.97857e-14 / 2.04433e-16 / 5.68434e-14 | 2.42515e-09 / 2.67799e-11 / 1.60753e-09 | 通过 |
| Miscellaneous/Demo 2.zmx | 5 / 5 | 2.86429e-14 / 2.48253e-16 / 2.84217e-14 | 2.86429e-14 / 2.48253e-16 / 2.84217e-14 | 通过 |
| Miscellaneous/Embedded objects.zmx | 5 / 5 | 8.67217e-12 / 4.03685e-14 / 4.718e-12 | 8.67217e-12 / 4.03685e-14 / 4.718e-12 | 通过 |
| Miscellaneous/Lens in lens.zmx | 5 / 5 | 4.47209e-15 / 2.23779e-16 / 5.68434e-14 | 4.33043e-15 / 2.2388e-16 / 5.68434e-14 | 通过 |
| Miscellaneous/Lens with hole straddled.zmx | 5 / 5 | 3.66205e-15 / 3.34509e-16 / 2.84217e-14 | 3.66205e-15 / 3.34509e-16 / 2.84217e-14 | 通过 |
| Miscellaneous/Lens with hole.zmx | 5 / 5 | 3.66205e-15 / 3.34509e-16 / 2.84217e-14 | 7.13658e-15 / 8.35553e-17 / 2.84217e-14 | 通过 |
| Miscellaneous/Mirror with hole.zmx | 5 / 5 | 7.65329e-15 / 7.45277e-16 / 8.52651e-14 | 1.43214e-14 / 4.57967e-16 / 2.84217e-14 | 通过 |
| Miscellaneous/Multiple mirror telescope.zmx | 30 / 30 | 8.07961e-11 / 2.40477e-14 / 6.33008e-10 | 1.11761e-10 / 3.85247e-14 / 9.31323e-10 | 通过 |
| Miscellaneous/Toroid lens.zmx | 10 / 10 | 7.06504e-13 / 3.93057e-14 / 2.0691e-11 | 2.41263e-13 / 1.26687e-14 / 9.12337e-12 | 通过 |
| Miscellaneous/Torus pipe.zmx | 5 / 5 | 2.08177e-11 / 6.1201e-13 / 2.07478e-12 | 1.43789e-11 / 6.29799e-13 / 8.52651e-13 | 通过 |
| Prisms/30 60 90 prism.zmx | 5 / 5 | 2.68545e-15 / 7.9203e-16 / 7.10543e-15 | 2.68545e-15 / 7.9203e-16 / 7.10543e-15 | 通过 |
| Prisms/45 degree apex pair.zmx | 5 / 5 | 4.67118e-15 / 1.05456e-15 / 7.10543e-15 | 4.67118e-15 / 1.05456e-15 / 7.10543e-15 | 通过 |
| Prisms/Abbe reversion.zmx | 5 / 5 | 4.45837e-16 / 2.22072e-16 / 1.77636e-15 | 4.45837e-16 / 2.22072e-16 / 1.77636e-15 | 通过 |
| Prisms/Abbe roof.ZMX | 5 / 5 | 7.19164e-15 / 1.11022e-16 / 2.84217e-14 | 2.13163e-14 / 1.11022e-16 / 2.84217e-14 | 通过 |
| Prisms/Amici roof with penta prism.zmx | 5 / 5 | 6.71891e-15 / 2.59844e-15 / 1.42109e-14 | 7.61232e-15 / 2.59844e-15 / 1.42109e-14 | 通过 |
| Prisms/Bauernfeind prism.zmx | 5 / 5 | 6.32827e-15 / 8.9509e-16 / 3.55271e-15 | 4.996e-15 / 8.9509e-16 / 3.55271e-15 | 通过 |
| Prisms/Corner Cube using POB.ZMX | 5 / 5 | 4.6302e-14 / 4.8443e-16 / 5.68434e-14 | 4.72533e-14 / 3.89788e-16 / 2.84217e-14 | 通过 |
| Prisms/Double dove prism.zmx | 5 / 5 | 3.88578e-16 / 2.48253e-16 / 3.55271e-15 | 3.88578e-16 / 2.48253e-16 / 3.55271e-15 | 通过 |
| Prisms/Half penta prisms and amici roof.zmx | 5 / 5 | 4.33458e-15 / 1.2021e-15 / 7.10543e-15 | 4.33458e-15 / 1.2021e-15 / 7.10543e-15 | 通过 |
| Prisms/Leman roof.zmx | 5 / 5 | 5.00371e-16 / 0 / 7.10543e-15 | 1.39559e-15 / 0 / 3.55271e-15 | 通过 |
| Prisms/Pechan prism.zmx | 5 / 5 | 6.50872e-15 / 1.69867e-15 / 7.10543e-15 | 6.50872e-15 / 1.69867e-15 / 7.10543e-15 | 通过 |
| Prisms/Penta prisms.ZMX | 5 / 5 | 1.6348e-14 / 3.2578e-15 / 2.4869e-14 | 1.6348e-14 / 3.2578e-15 / 2.4869e-14 | 通过 |
| Reflectors/Cylinder faceted reflector.zmx | 5 / 5 | 3.92108e-14 / 3.63216e-16 / 5.68434e-14 | 3.92108e-14 / 3.63216e-16 / 5.68434e-14 | 通过 |
| Reflectors/Lamp reflector faceted bell.ZMX | 5 / 5 | 9.50785e-13 / 6.72615e-15 / 1.7053e-13 | 9.54947e-13 / 8.87779e-15 / 1.13687e-13 | 通过 |
| Reflectors/Lamp reflector faceted cone.ZMX | 5 / 5 | 3.69907e-13 / 4.72918e-15 / 9.9476e-14 | 3.63303e-13 / 4.72918e-15 / 8.52651e-14 | 通过 |
| Reflectors/Lamp reflector hyperhemisphere.ZMX | 5 / 5 | 3.55271e-14 / 5.46552e-15 / 2.55795e-13 | 3.77659e-14 / 4.94174e-15 / 2.27374e-13 | 通过 |
| Reflectors/Radial faceted reflector.ZMX | 5 / 5 | 1.68915e-13 / 7.45608e-16 / 1.13687e-13 | 1.67176e-13 / 7.30473e-16 / 5.68434e-14 | 通过 |
| Reflectors/Toroidal faceted reflector.ZMX | 5 / 5 | 1.80001e-12 / 8.62793e-15 / 1.13687e-13 | 1.80088e-12 / 8.64871e-15 / 1.7053e-13 | 通过 |
| Scattering/Bubbles in lens.ZMX | 5 / 5 | 8.08636e-15 / 2.30555e-16 / 2.84217e-14 | 5.42194e-15 / 4.45307e-16 / 5.68434e-14 | 通过 |
