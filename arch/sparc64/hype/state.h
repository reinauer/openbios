/* Indices in struct hype_arch.saved shared with the trap handlers. */
#define HV_VERSIONS    8
#define HV_OUT         10
#define HV_OUT_END     11
#define HV_SIZE        12
#define HV_RAM         13
#define HV_TSB_8K      14
#define HV_TSB_4M      15
#define HV_QUEUE_BASE  16  /* Four pairs of real address and entry count */
#define HV_QUEUE_COUNT 17

#ifdef __ASSEMBLER__
#define SLOT(n) (32 + 8 * (n))
#endif
