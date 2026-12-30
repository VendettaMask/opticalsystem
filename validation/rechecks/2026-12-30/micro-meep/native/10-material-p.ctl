(set! dimensions 3)
(set! geometry-lattice (make lattice (size 0.04 0.02 2.40)))
(set! resolution 100)
(set! Courant 0.47149516679144476)
(define-param nm 600)
(define f0 (/ 1000.0 nm))
(set! k-point (vector3 0 0 0))
(set! eps-averaging? false)
(set! pml-layers (list (make pml (direction Z) (thickness 0.32) (R-asymptotic 1e-12) (mean-stretch 2.0))))
(set! sources (list (make source
  (src (make gaussian-src (frequency (/ 1.0 0.5625)) (width 0.5) (cutoff 6)))
  (component Ex) (center 0 0 0.76) (size 0.04 0.02 0))))
(define mat-Silica (make medium (epsilon 1) (E-susceptibilities
  (make lorentzian-susceptibility (frequency 10.566451610600422) (gamma 0) (sigma 1.09759195))
)))
(define mat-Si (make medium (epsilon 1) (E-susceptibilities
  (make lorentzian-susceptibility (frequency 3.5026664626386803) (gamma 0.0) (sigma 8.76635399))
  (make lorentzian-susceptibility (frequency 2.657551301137781) (gamma 0.1247721603536159) (sigma 1.93327988))
)))
(set! geometry (list
  (make block (material mat-Silica) (center 0 0 -0.464999999) (size infinity infinity 0.3))
  (make block (material mat-Si) (center -1e-9 -1e-9 -0.284999999) (size 0.02 infinity 0.06))
))


; Material monitor with the actual finite-frequency susceptibility.
(run-until 0)
(for-each (lambda (x)
   (let* ((pos (vector3 x 0 -0.285))
          (eps (meep-fields-get-eps fields pos f0))
          (idx (sqrt eps)))
      (print "material," x "," (real-part eps) "," (imag-part eps) ","
               (real-part idx) "," (imag-part idx) "\n")))
  (list -0.02 -0.01 0.0 0.01))
