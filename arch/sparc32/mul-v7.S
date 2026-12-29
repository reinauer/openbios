/*
 * Multiplication for compilers that do not use the instructions of SPARC V8
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

        .text
        .align  4

/* The lower half comes back in %o0 and the upper half in %o1 */
        .globl  .umul, .mul
.umul:
        /* The steps take the second operand as signed, 2^32 less than it is */
        sra     %o1, 31, %o5
        and     %o5, %o0, %o5
        ba      multiply
         neg    %o5
.mul:
        /* A negative first operand counts as 2^32 more than it is */
        sra     %o0, 31, %o5
        and     %o5, %o1, %o5
multiply:
        wr      %o0, 0, %y
        nop
        nop
        nop
        andcc   %g0, %g0, %o4
        .rept   32
        mulscc  %o4, %o1, %o4
        .endr
        mulscc  %o4, %g0, %o4
        rd      %y, %o0
        retl
         sub    %o4, %o5, %o1
