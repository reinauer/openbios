\ tag: historical and pre open firmware fcode functions
\ 
\ this code implements IEEE 1275-1994 ch. H.2.2 and 5.3.1.1.1
\ 
\ Copyright (C) 2003 Stefan Reinauer
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

\ H.2.2 Non-implemented FCodes
\ Pre-Open Firmware systems assigned the following FCode numbers,
\ but the functions were not supported. These FCode numbers stay 
\ reserved to avoid confusion.

: non-implemented 
  ." Non-implemented historical or pre-Open Firmware FCode occurred." cr 
  end0
  ;

: adr-mask		non-implemented ;
: b(code)		non-implemented ;
: 4-byte-id		non-implemented ;
: convert		non-implemented ;
: frame-buffer-busy?	non-implemented ;
: poll-packet		non-implemented ;
: return-buffer		non-implemented ;
: set-token-table	non-implemented ;
: set-table		non-implemented ;
: xmit-packet		non-implemented ;

\ historical fcode words defined by 5.3.1.1.1

30000 constant fcode-version    \ this opcode is considered obsolete
30000 constant firmware-version \ this opcode is considered obsolete

\ historical - Returns the type of processor.
\ 0x5 indicates SPARC, other values are not used.
\ ?? this could be set by the kernel during bootstrap.
deadbeef constant processor-type ( -- processor-type )

[IFDEF] CONFIG_MRCOFFEE
\ This machine has no slots for old cards, and little room for more words
: memmap		non-implemented ;
: >physical		non-implemented ;
: my-params 		non-implemented ;
: intr			non-implemented ;
: driver		non-implemented ;
: group-code		non-implemented ;
: probe 		non-implemented ;
[ELSE]

\ map-low, but with the space of the address given by the caller
: memmap ( physoffset space size -- virtual )
  " map-in" $call-parent
;

\ The address itself without an MMU node, and on machines with one cell for a
\ physical address the space is 0
: >physical ( virtual -- physoffset space )
  0 0 rot                              ( 0 0 virtual )
  " /chosen" find-package 0= if nip swap exit then
  " mmu" rot get-package-property if nip swap exit then
  decode-int -rot 2drop                ( 0 0 virtual ihandle )
  depth >r                             ( 0 0 virtual ihandle  R: depth )
  " translate" rot $call-method        ( 0 0 [phys.. mode] flag )
  0= if r> drop exit then drop         ( 0 0 phys.. )
  depth r> = if 2swap 2drop else -rot drop then
;

: (own-property) ( name-str name-len -- true | prop-addr prop-len false )
  my-self ?dup if >in.device-node @ else active-package then
  get-package-property
;

: my-params ( -- addr len )
  " params" (own-property) if 0 0 then
;

\ Creates "intr" out of the CPU level and the vector, and "interrupts" out of
\ the SBus level, unless the node has it.
: intr ( sbus-interrupt# vector -- )
  over sbus-intr>cpu encode-int rot encode-int encode+ " intr" property
  " interrupts" (own-property) if
    encode-int " interrupts" property
  else
    3drop
  then
;

\ The name without the manufacturer
: driver ( addr len -- )
  2dup h# 2c left-parse-string 2drop   ( addr len rest-addr rest-len )
  dup if 2swap then 2drop device-name
;

\ Self-tests of cards store a number here, for the messages of
\ memory-test-suite. Ours has none.
variable group-code

: probe ( arg-addr arg-len reg-addr reg-len fcode-addr fcode-len -- )
  " probe-self" my-self $call-method
;

[THEN]
