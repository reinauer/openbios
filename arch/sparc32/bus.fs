\ Units and memory for DMA on SBus
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

\ Early SBus unit/mapping helpers before SBus FCode module runs
: decode-unit-sbus ( str len -- id lun )
  2 parse-nhex
;

: encode-unit-sbus ( id lun -- str len )
  swap
  pocket tohexstr
  " ," pocket tmpstrcat >r
  rot pocket tohexstr r> tmpstrcat drop
;

defer map-in-sbus
defer map-out-sbus

\ ---------
\ DMA words
\ ---------

\ The memory for DMA cannot go back to where it came from. Freed blocks form a
\ list, with the next block and the size in the first two cells.
0 value dma-free-list
defer sparc32-dma-new  ( size -- virt )

: dma-pages  ( size -- size' )  h# fff + h# fff invert and ;

: sparc32-dma-reuse  ( size -- virt | 0 )
  dma-pages 0 dma-free-list
  begin ?dup while                      ( size prev block )
    2 pick over cell+ @ = if
      dup @ rot ?dup if ! else to dma-free-list then
      nip exit
    then
    nip dup @
  repeat
  2drop 0
;

: sparc32-dma-alloc  ( size -- virt )
  dup sparc32-dma-reuse ?dup if nip else sparc32-dma-new then
;

: sparc32-dma-free  ( virt size -- )
  dma-pages over cell+ !
  dma-free-list over ! to dma-free-list
;

: sparc32-dma-map-out  ( virt devaddr size -- )
  (dma-sync)
;

['] sparc32-dma-alloc to (dma-alloc)
['] sparc32-dma-free to (dma-free)
['] sparc32-dma-map-out to (dma-map-out)
