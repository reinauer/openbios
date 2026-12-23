\ tag: IEEE 1275-1994 3.6.5 /memory and MMU (/virtual-memory) methods
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

0 value (ofmem-phys-2cell?)

defer (ofmem-claim-phys)
defer (ofmem-release-phys)
defer (ofmem-retain-phys)
defer (ofmem-claim-virt)
defer (ofmem-release-virt)
defer (ofmem-map)
defer (ofmem-unmap)
defer (ofmem-translate)
defer (ofmem-cif-claim)
defer (ofmem-cif-release)

\ -------------------------------------------------------------------------
\ IEEE 1275-1994 section 3.6.5 /memory methods
\ -------------------------------------------------------------------------

\ claim ( [phys.lo [phys.hi]] size align -- base.lo [base.hi] )
: (mem-claim)
  (ofmem-claim-phys)
  ;

\ release ( phys.lo [phys.hi] size -- )
: (mem-release)
  (ofmem-release-phys)
  ;

\ SUNW,retain ( name-cstr [phys.lo [phys.hi]] size align -- base.lo [base.hi] )
: (mem-retain)
  dup if
    rot drop
  else
    (ofmem-phys-2cell?) if
      2>r 2>r drop 2r> 2r>
    else
      2>r nip 2r>
    then
  then
  (ofmem-retain-phys)
  ;

\ -------------------------------------------------------------------------
\ IEEE 1275-1994 section 3.6.5 MMU (/virtual-memory or CPU) methods
\ -------------------------------------------------------------------------

\ claim ( [virt] size align -- base )
: (mmu-claim)
  (ofmem-claim-virt)
  ;

\ release ( virt size -- )
: (mmu-release)
  (ofmem-release-virt)
  ;

\ map ( phys.lo [phys.hi] virt size mode -- )
: (mmu-map)
  (ofmem-map) if
    ." MMU: map failure" cr
    -13 throw
  then
  ;

\ unmap ( virt size -- )
: (mmu-unmap)
  (ofmem-unmap)
  ;

\ translate ( virt -- false | phys.lo [phys.hi] mode true )
: (mmu-translate)
  (ofmem-translate)
  ;

\ modify ( virt size mode -- )
: (mmu-modify)
  >r >r dup (ofmem-translate) if
    drop
    (ofmem-phys-2cell?) if
      rot
    else
      swap
    then
    r> r> (mmu-map)
  else
    drop r> r> 2drop
  then
  ;

\ Client interface claim/release methods
: (cif-claim) ( virt size align -- base|-1 )
  (ofmem-cif-claim)
  ;

: (cif-release) ( virt size -- )
  (ofmem-cif-release)
  ;

\ -------------------------------------------------------------------------
\ Package method installers (invoked from ofmem_register)
\ -------------------------------------------------------------------------

: (mmu-install-open) ( -- )
  " open" active-package find-method if drop else ['] true " open" is-xt-func then
  " close" active-package find-method if drop else 0 " close" is-xt-func then
  ;

: install-memory-methods ( ph -- )
  ?dup 0= if exit then
  active-package >r
  active-package!
  (mmu-install-open)
  ['] (mem-claim)   " claim"       is-xt-func
  ['] (mem-release) " release"     is-xt-func
  ['] (mem-retain)  " SUNW,retain" is-xt-func
  r> active-package!
  ;

: install-mmu-methods ( ph -- )
  ?dup 0= if exit then
  active-package >r
  active-package!
  (mmu-install-open)
  ['] (mmu-claim)     " claim"     is-xt-func
  ['] (mmu-release)   " release"   is-xt-func
  ['] (mmu-map)       " map"       is-xt-func
  ['] (mmu-unmap)     " unmap"     is-xt-func
  ['] (mmu-modify)    " modify"    is-xt-func
  ['] (mmu-translate) " translate" is-xt-func
  r> active-package!
  ;

: install-cif-memory-methods ( -- )
  " /openprom/client-services" find-dev if
    active-package >r
    active-package!
    ['] (cif-claim)   " cif-claim"   is-xt-func
    ['] (cif-release) " cif-release" is-xt-func
    r> active-package!
  then
  ;
