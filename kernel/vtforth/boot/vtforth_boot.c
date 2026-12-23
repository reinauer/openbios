/*
 * boot/vtforth_boot.c - Zero-gforth C99 Bootstrap Host for VTForth
 *
 * Implements the ANS Forth subset required by vtforth.fs, compat.fs,
 * backend.fs, types.fs, verify.fs, and target.fs so VTForth can be
 * bootstrapped on any POSIX/x86_64 system with only a C99 compiler.
 */

#define _POSIX_C_SOURCE 200809L
#include <ctype.h>
#include <errno.h>
#include <fcntl.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <unistd.h>

typedef int64_t cell_t;
typedef uint64_t ucell_t;

#define DSTACK_MAX 4096
#define RSTACK_MAX 4096
#define MEM_SIZE   (16 * 1024 * 1024)
#define MAX_WORDS  4096
#define MAX_CODE   8192
#define CF_MAX     256

#define FLG_IMMED  1
#define FLG_SMUDGE 4

typedef enum {
    OP_NOP = 0,
    OP_LIT,
    OP_SLIT,
    OP_DOTS,
    OP_CALL,
    OP_RECURSE,
    OP_EXIT,
    OP_BRANCH,
    OP_0BRANCH,
    OP_DO,
    OP_QDO,
    OP_LOOP,
    OP_PLOOP,
    OP_LEAVE,
    OP_OF,
    OP_TO,
    OP_IS
} OpKind;

typedef struct {
    OpKind op;
    cell_t arg1;
    cell_t arg2;
} Instr;

typedef struct Word {
    char name[128];
    int nlen;
    int flags;
    void (*prim)(struct Word *w);
    cell_t param;
    Instr *code;
    int code_len;
    int code_cap;
} Word;

static cell_t ds[DSTACK_MAX];
static int sp = 0;

static cell_t rs[RSTACK_MAX];
static int rsp = 0;

static uint8_t *mem_base = NULL;
static size_t mem_dp = 0;

static Word dict[MAX_WORDS];
static int dict_cnt = 0;
static Word *cur_word = NULL;

static cell_t state_var = 0;
static cell_t base_var = 10;
static cell_t in_var = 0;
static cell_t src_addr_var = 0;
static cell_t src_len_var = 0;

static cell_t g_argc_cell = 0;
static cell_t g_argv_cell = 0;

static FILE *cur_fp = NULL;
static char line_buf[65536];
static char pad_buf[4096];
static char str_scratch[16][256];
static int str_toggle = 0;
static char num_buf[128];

typedef struct {
    int kind; /* 0=if/else, 1=begin, 2=while, 3=do, 4=leave, 5=case, 6=of, 7=endof */
    int pos;
} CfEntry;

static CfEntry cf_stk[CF_MAX];
static int cf_sp = 0;

static inline void push(cell_t v) {
    if (sp >= DSTACK_MAX) {
        fprintf(stderr, "vtforth_boot: data stack overflow\n");
        exit(1);
    }
    ds[sp++] = v;
}

static inline cell_t pop(void) {
    if (sp <= 0) {
        fprintf(stderr, "vtforth_boot: data stack underflow\n");
        exit(1);
    }
    return ds[--sp];
}

static inline void rpush(cell_t v) {
    if (rsp >= RSTACK_MAX) {
        fprintf(stderr, "vtforth_boot: return stack overflow\n");
        exit(1);
    }
    rs[rsp++] = v;
}

static inline cell_t rpop(void) {
    if (rsp <= 0) {
        fprintf(stderr, "vtforth_boot: return stack underflow\n");
        exit(1);
    }
    return rs[--rsp];
}

static int istr_eq(const char *a, int alen, const char *b, int blen) {
    if (alen != blen) return 0;
    for (int i = 0; i < alen; i++) {
        if (toupper((unsigned char)a[i]) != toupper((unsigned char)b[i])) return 0;
    }
    return 1;
}

static Word *find_word(const char *a, int u) {
    for (int i = dict_cnt - 1; i >= 0; i--) {
        if (dict[i].flags & FLG_SMUDGE) continue;
        if (istr_eq(dict[i].name, dict[i].nlen, a, u)) return &dict[i];
    }
    return NULL;
}

static Word *add_word(const char *a, int u, int flags, void (*prim)(Word *)) {
    if (dict_cnt >= MAX_WORDS) {
        fprintf(stderr, "vtforth_boot: dictionary full\n");
        exit(1);
    }
    Word *w = &dict[dict_cnt++];
    memset(w, 0, sizeof(*w));
    int n = u < 127 ? u : 127;
    memcpy(w->name, a, (size_t)n);
    w->name[n] = '\0';
    w->nlen = n;
    w->flags = flags;
    w->prim = prim;
    return w;
}

static uint8_t *mem_alloc_bytes(size_t n, int align8) {
    if (align8) {
        mem_dp = (mem_dp + 7u) & ~7u;
    }
    if (mem_dp + n > MEM_SIZE) {
        fprintf(stderr, "vtforth_boot: mem_base exhausted\n");
        exit(1);
    }
    uint8_t *p = mem_base + mem_dp;
    mem_dp += n;
    return p;
}

static void emit_op(OpKind op, cell_t a1, cell_t a2) {
    if (!cur_word) {
        fprintf(stderr, "vtforth_boot: emit_op outside word\n");
        exit(1);
    }
    if (cur_word->code_len >= cur_word->code_cap) {
        cur_word->code_cap = cur_word->code_cap ? cur_word->code_cap * 2 : 64;
        cur_word->code = (Instr *)realloc(cur_word->code, (size_t)cur_word->code_cap * sizeof(Instr));
        if (!cur_word->code) exit(1);
    }
    cur_word->code[cur_word->code_len].op = op;
    cur_word->code[cur_word->code_len].arg1 = a1;
    cur_word->code[cur_word->code_len].arg2 = a2;
    cur_word->code_len++;
}

static void exec_word(Word *w);

static void run_colon(Word *w) {
    int pc = 0;
    int len = w->code_len;
    Instr *code = w->code;
    while (pc < len) {
        Instr ins = code[pc];
        switch (ins.op) {
            case OP_NOP:
                pc++;
                break;
            case OP_LIT:
                push(ins.arg1);
                pc++;
                break;
            case OP_SLIT:
                push(ins.arg1);
                push(ins.arg2);
                pc++;
                break;
            case OP_DOTS:
                fwrite((const char *)(uintptr_t)ins.arg1, 1, (size_t)ins.arg2, stdout);
                pc++;
                break;
            case OP_CALL:
                exec_word((Word *)(uintptr_t)ins.arg1);
                pc++;
                break;
            case OP_RECURSE:
                run_colon(w);
                pc++;
                break;
            case OP_EXIT:
                return;
            case OP_BRANCH:
                pc = (int)ins.arg1;
                break;
            case OP_0BRANCH: {
                cell_t f = pop();
                if (f == 0) pc = (int)ins.arg1;
                else pc++;
                break;
            }
            case OP_DO: {
                cell_t idx = pop();
                cell_t lim = pop();
                rpush(lim);
                rpush(idx);
                pc++;
                break;
            }
            case OP_QDO: {
                cell_t idx = pop();
                cell_t lim = pop();
                if (idx == lim) {
                    pc = (int)ins.arg1;
                } else {
                    rpush(lim);
                    rpush(idx);
                    pc++;
                }
                break;
            }
            case OP_LOOP: {
                cell_t idx = rs[rsp - 1] + 1;
                cell_t lim = rs[rsp - 2];
                if (idx != lim) {
                    rs[rsp - 1] = idx;
                    pc = (int)ins.arg1;
                } else {
                    rsp -= 2;
                    pc++;
                }
                break;
            }
            case OP_PLOOP: {
                cell_t inc = pop();
                cell_t idx = rs[rsp - 1];
                cell_t lim = rs[rsp - 2];
                ucell_t diff = (ucell_t)(idx - lim);
                ucell_t shifted = diff ^ (1ULL << 63);
                ucell_t next = shifted + (ucell_t)inc;
                /* Signed 64-bit overflow check */
                int64_t s1 = (int64_t)shifted;
                int64_t sinc = (int64_t)inc;
                int64_t sres = (int64_t)next;
                int overflow = ((s1 ^ sinc) >= 0) && ((s1 ^ sres) < 0);
                if (!overflow) {
                    rs[rsp - 1] = idx + inc;
                    pc = (int)ins.arg1;
                } else {
                    rsp -= 2;
                    pc++;
                }
                break;
            }
            case OP_LEAVE:
                rsp -= 2;
                pc = (int)ins.arg1;
                break;
            case OP_OF: {
                cell_t test = pop();
                cell_t sel = ds[sp - 1];
                if (test == sel) {
                    pop(); /* drop selector */
                    pc++;
                } else {
                    pc = (int)ins.arg1;
                }
                break;
            }
            case OP_TO:
                ((Word *)(uintptr_t)ins.arg1)->param = pop();
                pc++;
                break;
            case OP_IS:
                ((Word *)(uintptr_t)ins.arg1)->param = pop();
                pc++;
                break;
        }
    }
}

static void exec_word(Word *w) {
    if (!w) {
        fprintf(stderr, "vtforth_boot: NULL xt executed\n");
        exit(1);
    }
    if (w->prim) w->prim(w);
    else run_colon(w);
}

/* Parsing helpers */
static int refill_line(void) {
    if (!cur_fp) return 0;
    if (!fgets(line_buf, sizeof(line_buf), cur_fp)) return 0;
    size_t len = strlen(line_buf);
    while (len > 0 && (line_buf[len - 1] == '\n' || line_buf[len - 1] == '\r')) {
        line_buf[--len] = '\0';
    }
    src_addr_var = (cell_t)(uintptr_t)line_buf;
    src_len_var = (cell_t)len;
    in_var = 0;
    return 1;
}

static void parse_delim(char delim, const char **out_a, int *out_u) {
    const char *src = (const char *)(uintptr_t)src_addr_var;
    cell_t len = src_len_var;
    cell_t start = in_var;
    if (start > len) start = len;
    cell_t i = start;
    while (i < len && src[i] != delim) i++;
    *out_a = src + start;
    *out_u = (int)(i - start);
    if (i < len && src[i] == delim) i++;
    in_var = i;
}

static void parse_name_tok(const char **out_a, int *out_u) {
    const char *src = (const char *)(uintptr_t)src_addr_var;
    cell_t len = src_len_var;
    cell_t i = in_var;
    while (i < len && (unsigned char)src[i] <= 32) i++;
    cell_t start = i;
    while (i < len && (unsigned char)src[i] > 32) i++;
    *out_a = src + start;
    *out_u = (int)(i - start);
    if (i < len) i++;
    in_var = i;
}

static int parse_number(const char *a, int u, cell_t *out) {
    if (u <= 0) return 0;
    int neg = 0;
    cell_t b = base_var;
    int i = 0;
    if (a[0] == '-') {
        neg = 1;
        i = 1;
    } else if (a[0] == '$') {
        b = 16;
        i = 1;
    }
    if (i >= u) return 0;
    ucell_t acc = 0;
    for (; i < u; i++) {
        unsigned char c = (unsigned char)toupper((unsigned char)a[i]);
        int d = -1;
        if (c >= '0' && c <= '9') d = c - '0';
        else if (c >= 'A' && c <= 'Z') d = c - 'A' + 10;
        if (d < 0 || d >= b) return 0;
        acc = acc * (ucell_t)b + (ucell_t)d;
    }
    cell_t val = (cell_t)acc;
    if (neg) val = -val;
    *out = val;
    return 1;
}

static void interpret_loop(void) {
    for (;;) {
        const char *a = NULL;
        int u = 0;
        parse_name_tok(&a, &u);
        if (u == 0) break;
        Word *w = find_word(a, u);
        if (w) {
            if ((w->flags & FLG_IMMED) || state_var == 0) {
                exec_word(w);
            } else {
                emit_op(OP_CALL, (cell_t)(uintptr_t)w, 0);
            }
        } else {
            cell_t num = 0;
            if (parse_number(a, u, &num)) {
                if (state_var) emit_op(OP_LIT, num, 0);
                else push(num);
            } else {
                fprintf(stderr, "vtforth_boot: unknown word '%.*s'\n", u, a);
                exit(1);
            }
        }
    }
}

static void include_file_path(const char *a, int u) {
    char path[1024];
    int n = u < 1023 ? u : 1023;
    memcpy(path, a, (size_t)n);
    path[n] = '\0';
    FILE *fp = fopen(path, "rb");
    if (!fp) {
        fprintf(stderr, "vtforth_boot: cannot open '%s': %s\n", path, strerror(errno));
        exit(1);
    }
    FILE *saved_fp = cur_fp;
    cell_t saved_sa = src_addr_var;
    cell_t saved_sl = src_len_var;
    cell_t saved_in = in_var;
    char *saved_line = strdup(line_buf);

    cur_fp = fp;
    while (refill_line()) {
        interpret_loop();
    }
    fclose(fp);

    cur_fp = saved_fp;
    src_addr_var = saved_sa;
    src_len_var = saved_sl;
    in_var = saved_in;
    if (saved_line) {
        strncpy(line_buf, saved_line, sizeof(line_buf) - 1);
        line_buf[sizeof(line_buf) - 1] = '\0';
        free(saved_line);
    }
}

/* Primitives */
static void p_noop(Word *w) { (void)w; }
static void p_const(Word *w) { push(w->param); }
static void p_create(Word *w) { push(w->param); }
static void p_value(Word *w) { push(w->param); }
static void p_defer(Word *w) {
    if (!w->param) {
        fprintf(stderr, "vtforth_boot: uninitialized DEFER '%s'\n", w->name);
        exit(1);
    }
    exec_word((Word *)(uintptr_t)w->param);
}

static void p_dup(Word *w) { (void)w; cell_t a = pop(); push(a); push(a); }
static void p_qdup(Word *w) { (void)w; cell_t a = ds[sp - 1]; if (a) push(a); }
static void p_drop(Word *w) { (void)w; (void)pop(); }
static void p_swap(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(b); push(a); }
static void p_over(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a); push(b); push(a); }
static void p_rot(Word *w) { (void)w; cell_t c = pop(), b = pop(), a = pop(); push(b); push(c); push(a); }
static void p_mrot(Word *w) { (void)w; cell_t c = pop(), b = pop(), a = pop(); push(c); push(a); push(b); }
static void p_nip(Word *w) { (void)w; cell_t b = pop(); (void)pop(); push(b); }
static void p_tuck(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(b); push(a); push(b); }
static void p_2dup(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a); push(b); push(a); push(b); }
static void p_2drop(Word *w) { (void)w; (void)pop(); (void)pop(); }
static void p_2swap(Word *w) { (void)w; cell_t d = pop(), c = pop(), b = pop(), a = pop(); push(c); push(d); push(a); push(b); }
static void p_2over(Word *w) { (void)w; cell_t d = pop(), c = pop(), b = pop(), a = pop(); push(a); push(b); push(c); push(d); push(a); push(b); }
static void p_pick(Word *w) { (void)w; cell_t u = pop(); push(ds[sp - 1 - u]); }
static void p_depth(Word *w) { (void)w; push((cell_t)sp); }

static void p_tor(Word *w) { (void)w; rpush(pop()); }
static void p_rfrom(Word *w) { (void)w; push(rpop()); }
static void p_rfet(Word *w) { (void)w; push(rs[rsp - 1]); }
static void p_2tor(Word *w) { (void)w; cell_t b = pop(), a = pop(); rpush(a); rpush(b); }
static void p_2rfrom(Word *w) { (void)w; cell_t b = rpop(), a = rpop(); push(a); push(b); }
static void p_2rfet(Word *w) { (void)w; push(rs[rsp - 2]); push(rs[rsp - 1]); }
static void p_i(Word *w) { (void)w; push(rs[rsp - 1]); }
static void p_j(Word *w) { (void)w; push(rs[rsp - 3]); }
static void p_unloop(Word *w) { (void)w; rsp -= 2; }

static void p_add(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a + b); }
static void p_sub(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a - b); }
static void p_mul(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a * b); }
static void p_div(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a / b); }
static void p_mod(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a % b); }
static void p_divmod(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a % b); push(a / b); }
static void p_udivmod(Word *w) { (void)w; ucell_t b = (ucell_t)pop(), a = (ucell_t)pop(); push((cell_t)(a % b)); push((cell_t)(a / b)); }
static void p_1add(Word *w) { (void)w; push(pop() + 1); }
static void p_1sub(Word *w) { (void)w; push(pop() - 1); }
static void p_2mul(Word *w) { (void)w; push(pop() * 2); }
static void p_2div(Word *w) { (void)w; push(pop() >> 1); }
static void p_negate(Word *w) { (void)w; push(-pop()); }
static void p_invert(Word *w) { (void)w; push(~pop()); }
static void p_abs(Word *w) { (void)w; cell_t a = pop(); push(a < 0 ? -a : a); }
static void p_min(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a < b ? a : b); }
static void p_max(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a > b ? a : b); }
static void p_and(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a & b); }
static void p_or(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a | b); }
static void p_xor(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a ^ b); }
static void p_lshift(Word *w) { (void)w; ucell_t b = (ucell_t)pop(), a = (ucell_t)pop(); push((cell_t)(b >= 64 ? 0 : (a << b))); }
static void p_rshift(Word *w) { (void)w; ucell_t b = (ucell_t)pop(), a = (ucell_t)pop(); push((cell_t)(b >= 64 ? 0 : (a >> b))); }

static void p_eq(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a == b ? -1 : 0); }
static void p_ne(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a != b ? -1 : 0); }
static void p_lt(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a < b ? -1 : 0); }
static void p_gt(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a > b ? -1 : 0); }
static void p_le(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a <= b ? -1 : 0); }
static void p_ge(Word *w) { (void)w; cell_t b = pop(), a = pop(); push(a >= b ? -1 : 0); }
static void p_ult(Word *w) { (void)w; ucell_t b = (ucell_t)pop(), a = (ucell_t)pop(); push(a < b ? -1 : 0); }
static void p_ugt(Word *w) { (void)w; ucell_t b = (ucell_t)pop(), a = (ucell_t)pop(); push(a > b ? -1 : 0); }
static void p_0eq(Word *w) { (void)w; push(pop() == 0 ? -1 : 0); }
static void p_0ne(Word *w) { (void)w; push(pop() != 0 ? -1 : 0); }
static void p_0lt(Word *w) { (void)w; push(pop() < 0 ? -1 : 0); }
static void p_0gt(Word *w) { (void)w; push(pop() > 0 ? -1 : 0); }
static void p_0le(Word *w) { (void)w; push(pop() <= 0 ? -1 : 0); }
static void p_0ge(Word *w) { (void)w; push(pop() >= 0 ? -1 : 0); }

static void p_fetch(Word *w) { (void)w; cell_t a = pop(); cell_t v; memcpy(&v, (const void *)(uintptr_t)a, 8); push(v); }
static void p_store(Word *w) { (void)w; cell_t a = pop(), v = pop(); memcpy((void *)(uintptr_t)a, &v, 8); }
static void p_2fetch(Word *w) {
    (void)w; cell_t a = pop(); cell_t v1, v2;
    memcpy(&v2, (const void *)(uintptr_t)a, 8);
    memcpy(&v1, (const void *)(uintptr_t)(a + 8), 8);
    push(v1); push(v2);
}
static void p_2store(Word *w) {
    (void)w; cell_t a = pop(), v2 = pop(), v1 = pop();
    memcpy((void *)(uintptr_t)a, &v2, 8);
    memcpy((void *)(uintptr_t)(a + 8), &v1, 8);
}
static void p_addstore(Word *w) { (void)w; cell_t a = pop(), n = pop(); cell_t v; memcpy(&v, (const void *)(uintptr_t)a, 8); v += n; memcpy((void *)(uintptr_t)a, &v, 8); }
static void p_cfetch(Word *w) { (void)w; cell_t a = pop(); push((cell_t)(*(const uint8_t *)(uintptr_t)a)); }
static void p_cstore(Word *w) { (void)w; cell_t a = pop(), v = pop(); *(uint8_t *)(uintptr_t)a = (uint8_t)(v & 0xff); }
static void p_cells(Word *w) { (void)w; push(pop() * 8); }
static void p_cellp(Word *w) { (void)w; push(pop() + 8); }
static void p_charp(Word *w) { (void)w; push(pop() + 1); }
static void p_count(Word *w) { (void)w; cell_t a = pop(); push(a + 1); push((cell_t)(*(const uint8_t *)(uintptr_t)a)); }

static void p_here(Word *w) { (void)w; push((cell_t)(uintptr_t)(mem_base + mem_dp)); }
static void p_allot(Word *w) { (void)w; cell_t n = pop(); if (n >= 0) mem_alloc_bytes((size_t)n, 0); else mem_dp -= (size_t)(-n); }
static void p_ccomma(Word *w) { (void)w; cell_t c = pop(); *mem_alloc_bytes(1, 0) = (uint8_t)(c & 0xff); }
static void p_comma(Word *w) { (void)w; cell_t v = pop(); uint8_t *p = mem_alloc_bytes(8, 0); memcpy(p, &v, 8); }
static void p_align(Word *w) { (void)w; mem_dp = (mem_dp + 7u) & ~7u; }
static void p_aligned(Word *w) { (void)w; push((pop() + 7) & ~7LL); }

static void p_cmove(Word *w) { (void)w; cell_t u = pop(), dst = pop(), src = pop(); if (u > 0) memmove((void *)(uintptr_t)dst, (const void *)(uintptr_t)src, (size_t)u); }
static void p_fill(Word *w) { (void)w; cell_t c = pop(), u = pop(), dst = pop(); if (u > 0) memset((void *)(uintptr_t)dst, (int)(c & 0xff), (size_t)u); }
static void p_erase(Word *w) { (void)w; cell_t u = pop(), dst = pop(); if (u > 0) memset((void *)(uintptr_t)dst, 0, (size_t)u); }
static void p_compare(Word *w) {
    (void)w;
    cell_t u2 = pop(), a2 = pop(), u1 = pop(), a1 = pop();
    cell_t m = u1 < u2 ? u1 : u2;
    int r = m > 0 ? memcmp((const void *)(uintptr_t)a1, (const void *)(uintptr_t)a2, (size_t)m) : 0;
    if (r < 0) push(-1);
    else if (r > 0) push(1);
    else if (u1 < u2) push(-1);
    else if (u1 > u2) push(1);
    else push(0);
}
static void p_slashstr(Word *w) { (void)w; cell_t n = pop(), u = pop(), a = pop(); push(a + n); push(u - n); }

static void p_pad(Word *w) { (void)w; push((cell_t)(uintptr_t)pad_buf); }
static void p_emit(Word *w) { (void)w; putchar((int)(pop() & 0xff)); }
static void p_type(Word *w) { (void)w; cell_t u = pop(), a = pop(); if (u > 0) fwrite((const char *)(uintptr_t)a, 1, (size_t)u, stdout); }
static void p_cr(Word *w) { (void)w; putchar('\n'); }
static void p_space(Word *w) { (void)w; putchar(' '); }
static void p_dot(Word *w) { (void)w; printf("%lld ", (long long)pop()); }
static void p_hex(Word *w) { (void)w; base_var = 16; }
static void p_decimal(Word *w) { (void)w; base_var = 10; }
static void p_base(Word *w) { (void)w; push((cell_t)(uintptr_t)&base_var); }
static void p_argc(Word *w) { (void)w; push((cell_t)(uintptr_t)&g_argc_cell); }
static void p_argv(Word *w) { (void)w; push((cell_t)(uintptr_t)&g_argv_cell); }
static void p_bye(Word *w) { (void)w; exit(0); }
static void p_abort(Word *w) { (void)w; fprintf(stderr, "ABORT\n"); exit(1); }

static int hld_pos = 128;
static void p_ltsharp(Word *w) { (void)w; hld_pos = 128; }
static void p_hold(Word *w) { (void)w; cell_t c = pop(); if (hld_pos > 0) num_buf[--hld_pos] = (char)c; }
static void p_sharp(Word *w) {
    (void)w;
    (void)pop(); /* hi */
    ucell_t lo = (ucell_t)pop();
    ucell_t b = (ucell_t)base_var;
    ucell_t rem = lo % b;
    lo /= b;
    char ch = (char)(rem < 10 ? ('0' + rem) : ('A' + rem - 10));
    if (hld_pos > 0) num_buf[--hld_pos] = ch;
    push((cell_t)lo);
    push(0);
}
static void p_sharps(Word *w) {
    (void)w;
    for (;;) {
        p_sharp(w);
        if ((ds[sp - 1] | ds[sp - 2]) == 0) break;
    }
}
static void p_sharpgt(Word *w) { (void)w; (void)pop(); (void)pop(); push((cell_t)(uintptr_t)(num_buf + hld_pos)); push(128 - hld_pos); }
static void p_stod(Word *w) { (void)w; cell_t n = pop(); push(n); push(n < 0 ? -1 : 0); }

static void p_allocate(Word *w) {
    (void)w;
    cell_t u = pop();
    void *p = calloc(1, (size_t)(u > 0 ? u : 1));
    if (!p) { push(0); push(-1); }
    else { push((cell_t)(uintptr_t)p); push(0); }
}
static void p_free(Word *w) { (void)w; void *p = (void *)(uintptr_t)pop(); free(p); push(0); }
static void p_resize(Word *w) {
    (void)w;
    cell_t u = pop();
    void *a1 = (void *)(uintptr_t)pop();
    void *p = realloc(a1, (size_t)(u > 0 ? u : 1));
    if (!p) { push((cell_t)(uintptr_t)a1); push(-1); }
    else { push((cell_t)(uintptr_t)p); push(0); }
}

static void p_openfile(Word *w) {
    (void)w;
    cell_t fam = pop(), u = pop(), a = pop();
    char path[1024];
    int n = u < 1023 ? (int)u : 1023;
    memcpy(path, (const char *)(uintptr_t)a, (size_t)n);
    path[n] = '\0';
    int oflags = (fam == 0) ? O_RDONLY : (fam == 1 ? O_WRONLY : O_RDWR);
    int fd = open(path, oflags, 0644);
    if (fd < 0) { push(0); push(errno ? errno : -1); }
    else { push((cell_t)fd); push(0); }
}

static void p_createfile(Word *w) {
    (void)w;
    (void)pop(); /* fam */
    cell_t u = pop(), a = pop();
    char path[1024];
    int n = u < 1023 ? (int)u : 1023;
    memcpy(path, (const char *)(uintptr_t)a, (size_t)n);
    path[n] = '\0';
    int fd = open(path, O_WRONLY | O_CREAT | O_TRUNC, 0644);
    if (fd < 0) { push(0); push(errno ? errno : -1); }
    else { push((cell_t)fd); push(0); }
}

static void p_closefile(Word *w) { (void)w; int fd = (int)pop(); push(close(fd) == 0 ? 0 : -1); }

static void p_readfile(Word *w) {
    (void)w;
    int fd = (int)pop();
    cell_t u = pop(), a = pop();
    ssize_t total = 0;
    while (total < u) {
        ssize_t r = read(fd, (uint8_t *)(uintptr_t)a + total, (size_t)(u - total));
        if (r < 0) {
            if (errno == EINTR) continue;
            push((cell_t)total); push(-1); return;
        }
        if (r == 0) break;
        total += r;
    }
    push((cell_t)total);
    push(0);
}

static void p_writefile(Word *w) {
    (void)w;
    int fd = (int)pop();
    cell_t u = pop(), a = pop();
    ssize_t total = 0;
    while (total < u) {
        ssize_t r = write(fd, (const uint8_t *)(uintptr_t)a + total, (size_t)(u - total));
        if (r < 0) {
            if (errno == EINTR) continue;
            push(-1); return;
        }
        total += r;
    }
    push(0);
}

static void p_system(Word *w) {
    (void)w;
    cell_t u = pop(), a = pop();
    char cmd[1024];
    int n = u < 1023 ? (int)u : 1023;
    memcpy(cmd, (const char *)(uintptr_t)a, (size_t)n);
    cmd[n] = '\0';
    int rc = system(cmd);
    (void)rc;
}

static void p_parse(Word *w) {
    (void)w;
    char delim = (char)pop();
    const char *a;
    int u;
    parse_delim(delim, &a, &u);
    push((cell_t)(uintptr_t)a);
    push((cell_t)u);
}

static void p_parsename(Word *w) {
    (void)w;
    const char *a;
    int u;
    parse_name_tok(&a, &u);
    push((cell_t)(uintptr_t)a);
    push((cell_t)u);
}

static void p_refill(Word *w) { (void)w; push(refill_line() ? -1 : 0); }

static void p_execparsing(Word *w) {
    (void)w;
    Word *xt = (Word *)(uintptr_t)pop();
    cell_t u = pop(), a = pop();
    cell_t sa = src_addr_var, sl = src_len_var, inv = in_var;
    FILE *sfp = cur_fp;
    src_addr_var = a;
    src_len_var = u;
    in_var = 0;
    cur_fp = NULL;
    exec_word(xt);
    src_addr_var = sa;
    src_len_var = sl;
    in_var = inv;
    cur_fp = sfp;
}

static void p_include(Word *w) {
    (void)w;
    const char *a;
    int u;
    parse_name_tok(&a, &u);
    include_file_path(a, u);
}

static void p_execute(Word *w) { (void)w; exec_word((Word *)(uintptr_t)pop()); }

/* Defining & compiling words */
static void p_colon(Word *w) {
    (void)w;
    const char *a;
    int u;
    parse_name_tok(&a, &u);
    cur_word = add_word(a, u, FLG_SMUDGE, NULL);
    cf_sp = 0;
    state_var = 1;
}

static void p_semi(Word *w) {
    (void)w;
    if (cf_sp != 0) {
        fprintf(stderr, "vtforth_boot: unbalanced control flow in '%s'\n", cur_word ? cur_word->name : "?");
        exit(1);
    }
    emit_op(OP_EXIT, 0, 0);
    cur_word->flags &= ~FLG_SMUDGE;
    cur_word = NULL;
    state_var = 0;
}

static void p_immed(Word *w) {
    (void)w;
    if (cur_word) cur_word->flags |= FLG_IMMED;
    else if (dict_cnt > 0) dict[dict_cnt - 1].flags |= FLG_IMMED;
}

static void p_lbrac(Word *w) { (void)w; state_var = 0; }
static void p_rbrac(Word *w) { (void)w; state_var = 1; }
static void p_exit(Word *w) { (void)w; emit_op(OP_EXIT, 0, 0); }
static void p_recurse(Word *w) { (void)w; emit_op(OP_RECURSE, 0, 0); }

static void p_const_def(Word *w) {
    (void)w;
    const char *a; int u;
    parse_name_tok(&a, &u);
    Word *nw = add_word(a, u, 0, p_const);
    nw->param = pop();
}

static void p_create_def(Word *w) {
    (void)w;
    const char *a; int u;
    parse_name_tok(&a, &u);
    Word *nw = add_word(a, u, 0, p_create);
    uint8_t *p = mem_alloc_bytes(0, 1);
    nw->param = (cell_t)(uintptr_t)p;
}

static void p_var_def(Word *w) {
    p_create_def(w);
    uint8_t *p = mem_alloc_bytes(8, 0);
    memset(p, 0, 8);
}

static void p_value_def(Word *w) {
    (void)w;
    const char *a; int u;
    parse_name_tok(&a, &u);
    Word *nw = add_word(a, u, 0, p_value);
    nw->param = pop();
}

static void p_to(Word *w) {
    (void)w;
    const char *a; int u;
    parse_name_tok(&a, &u);
    Word *tw = find_word(a, u);
    if (!tw) { fprintf(stderr, "vtforth_boot: TO '%.*s' not found\n", u, a); exit(1); }
    if (state_var) emit_op(OP_TO, (cell_t)(uintptr_t)tw, 0);
    else tw->param = pop();
}

static void p_defer_def(Word *w) {
    (void)w;
    const char *a; int u;
    parse_name_tok(&a, &u);
    add_word(a, u, 0, p_defer);
}

static void p_is(Word *w) {
    (void)w;
    const char *a; int u;
    parse_name_tok(&a, &u);
    Word *tw = find_word(a, u);
    if (!tw) { fprintf(stderr, "vtforth_boot: IS '%.*s' not found\n", u, a); exit(1); }
    if (state_var) emit_op(OP_IS, (cell_t)(uintptr_t)tw, 0);
    else tw->param = pop();
}

static void p_defer_at(Word *w) {
    (void)w;
    /* Unused in bootstrap, here for completeness */
    Word *tw = (Word *)(uintptr_t)pop();
    push(tw->param);
}

static void p_tick(Word *w) {
    (void)w;
    const char *a; int u;
    parse_name_tok(&a, &u);
    Word *tw = find_word(a, u);
    if (!tw) { fprintf(stderr, "vtforth_boot: ' '%.*s' not found\n", u, a); exit(1); }
    push((cell_t)(uintptr_t)tw);
}

static void p_btick(Word *w) {
    (void)w;
    const char *a; int u;
    parse_name_tok(&a, &u);
    Word *tw = find_word(a, u);
    if (!tw) { fprintf(stderr, "vtforth_boot: ['] '%.*s' not found\n", u, a); exit(1); }
    emit_op(OP_LIT, (cell_t)(uintptr_t)tw, 0);
}

static void p_bchar(Word *w) {
    (void)w;
    const char *a; int u;
    parse_name_tok(&a, &u);
    emit_op(OP_LIT, u > 0 ? (cell_t)(unsigned char)a[0] : 0, 0);
}

static void p_char(Word *w) {
    (void)w;
    const char *a; int u;
    parse_name_tok(&a, &u);
    push(u > 0 ? (cell_t)(unsigned char)a[0] : 0);
}

static void p_backslash(Word *w) { (void)w; in_var = src_len_var; }
static void p_paren(Word *w) { (void)w; const char *a; int u; parse_delim(')', &a, &u); }

static void p_squote(Word *w) {
    (void)w;
    const char *a; int u;
    parse_delim('"', &a, &u);
    if (state_var) {
        uint8_t *p = mem_alloc_bytes((size_t)(u > 0 ? u : 1), 0);
        if (u > 0) memcpy(p, a, (size_t)u);
        emit_op(OP_SLIT, (cell_t)(uintptr_t)p, (cell_t)u);
    } else {
        int n = u < 255 ? u : 255;
        char *buf = str_scratch[str_toggle];
        str_toggle = (str_toggle + 1) & 15;
        if (n > 0) memcpy(buf, a, (size_t)n);
        push((cell_t)(uintptr_t)buf);
        push((cell_t)n);
    }
}

static void p_literal(Word *w) { (void)w; emit_op(OP_LIT, pop(), 0); }
static void p_sliteral(Word *w) {
    (void)w;
    cell_t u = pop(), a = pop();
    uint8_t *p = mem_alloc_bytes((size_t)(u > 0 ? u : 1), 0);
    if (u > 0) memcpy(p, (const void *)(uintptr_t)a, (size_t)u);
    emit_op(OP_SLIT, (cell_t)(uintptr_t)p, u);
}

static void p_dotquote(Word *w) {
    (void)w;
    const char *a; int u;
    parse_delim('"', &a, &u);
    if (state_var) {
        uint8_t *p = mem_alloc_bytes((size_t)(u > 0 ? u : 1), 0);
        if (u > 0) memcpy(p, a, (size_t)u);
        emit_op(OP_DOTS, (cell_t)(uintptr_t)p, (cell_t)u);
    } else {
        if (u > 0) fwrite(a, 1, (size_t)u, stdout);
    }
}

/* Control flow */
static void cf_push(int kind, int pos) { cf_stk[cf_sp].kind = kind; cf_stk[cf_sp].pos = pos; cf_sp++; }
static CfEntry cf_pop(void) { return cf_stk[--cf_sp]; }

static void p_if(Word *w) { (void)w; cf_push(0, cur_word->code_len); emit_op(OP_0BRANCH, 0, 0); }
static void p_else(Word *w) {
    (void)w;
    int jmp_pos = cur_word->code_len;
    emit_op(OP_BRANCH, 0, 0);
    CfEntry e = cf_pop();
    cur_word->code[e.pos].arg1 = cur_word->code_len;
    cf_push(0, jmp_pos);
}
static void p_then(Word *w) {
    (void)w;
    CfEntry e = cf_pop();
    cur_word->code[e.pos].arg1 = cur_word->code_len;
}

static void p_begin(Word *w) { (void)w; cf_push(1, cur_word->code_len); }
static void p_while(Word *w) {
    (void)w;
    CfEntry b = cf_pop();
    int wh = cur_word->code_len;
    emit_op(OP_0BRANCH, 0, 0);
    cf_push(2, wh);
    cf_push(b.kind, b.pos);
}
static void p_repeat(Word *w) {
    (void)w;
    CfEntry b = cf_pop();
    CfEntry wh = cf_pop();
    emit_op(OP_BRANCH, b.pos, 0);
    cur_word->code[wh.pos].arg1 = cur_word->code_len;
}
static void p_until(Word *w) { (void)w; CfEntry b = cf_pop(); emit_op(OP_0BRANCH, b.pos, 0); }
static void p_again(Word *w) { (void)w; CfEntry b = cf_pop(); emit_op(OP_BRANCH, b.pos, 0); }

static void p_do(Word *w) {
    (void)w;
    emit_op(OP_DO, 0, 0);
    cf_push(3, cur_word->code_len);
}
static void p_qdo(Word *w) {
    (void)w;
    int qpos = cur_word->code_len;
    emit_op(OP_QDO, 0, 0);
    cf_push(4, qpos); /* mark QDO fixup using leave kind */
    cf_push(3, cur_word->code_len);
}
static void p_leave(Word *w) {
    (void)w;
    int idx = cf_sp - 1;
    while (idx >= 0 && cf_stk[idx].kind != 3) idx--;
    if (idx < 0) {
        fprintf(stderr, "vtforth_boot: LEAVE outside DO..LOOP in '%s'\n", cur_word ? cur_word->name : "?");
        exit(2);
    }
    int lpos = cur_word->code_len;
    emit_op(OP_LEAVE, 0, 0);
    for (int i = cf_sp; i > idx; i--) {
        cf_stk[i] = cf_stk[i - 1];
    }
    cf_stk[idx].kind = 4;
    cf_stk[idx].pos = lpos;
    cf_sp++;
}
static void patch_loop_end(int end_pc) {
    CfEntry d = cf_pop();
    cur_word->code[end_pc - 1].arg1 = d.pos;
    while (cf_sp > 0 && cf_stk[cf_sp - 1].kind == 4) {
        CfEntry lv = cf_pop();
        cur_word->code[lv.pos].arg1 = end_pc;
    }
}
static void p_loop(Word *w) { (void)w; emit_op(OP_LOOP, 0, 0); patch_loop_end(cur_word->code_len); }
static void p_ploop(Word *w) { (void)w; emit_op(OP_PLOOP, 0, 0); patch_loop_end(cur_word->code_len); }

static void p_case(Word *w) { (void)w; cf_push(5, 0); }
static void p_of(Word *w) { (void)w; int p = cur_word->code_len; emit_op(OP_OF, 0, 0); cf_push(6, p); }
static void p_endof(Word *w) {
    (void)w;
    CfEntry ofe = cf_pop();
    int j = cur_word->code_len;
    emit_op(OP_BRANCH, 0, 0);
    cur_word->code[ofe.pos].arg1 = cur_word->code_len;
    cf_push(7, j);
}
static void p_endcase(Word *w) {
    (void)w;
    Word *dw = find_word("DROP", 4);
    emit_op(OP_CALL, (cell_t)(uintptr_t)dw, 0);
    int end_pc = cur_word->code_len;
    while (cf_sp > 0 && cf_stk[cf_sp - 1].kind == 7) {
        CfEntry ej = cf_pop();
        cur_word->code[ej.pos].arg1 = end_pc;
    }
    if (cf_sp > 0 && cf_stk[cf_sp - 1].kind == 5) (void)cf_pop();
}

static void p_defined(Word *w) { (void)w; const char *a; int u; parse_name_tok(&a, &u); push(find_word(a, u) ? -1 : 0); }
static void p_undefined(Word *w) { (void)w; const char *a; int u; parse_name_tok(&a, &u); push(find_word(a, u) ? 0 : -1); }

static void p_belse(Word *w) {
    (void)w;
    int depth = 1;
    while (depth > 0) {
        const char *a; int u;
        parse_name_tok(&a, &u);
        if (u == 0) {
            if (!refill_line()) return;
            continue;
        }
        if (istr_eq(a, u, "[IF]", 4)) depth++;
        else if (istr_eq(a, u, "[THEN]", 6)) depth--;
    }
}

static void p_bif(Word *w) {
    (void)w;
    cell_t flag = pop();
    if (flag) return;
    int depth = 1;
    while (depth > 0) {
        const char *a; int u;
        parse_name_tok(&a, &u);
        if (u == 0) {
            if (!refill_line()) return;
            continue;
        }
        if (istr_eq(a, u, "[IF]", 4)) depth++;
        else if (istr_eq(a, u, "[ELSE]", 6)) { if (depth == 1) return; }
        else if (istr_eq(a, u, "[THEN]", 6)) depth--;
    }
}

static void init_prims(void) {
    add_word("DUP", 3, 0, p_dup);
    add_word("?DUP", 4, 0, p_qdup);
    add_word("DROP", 4, 0, p_drop);
    add_word("SWAP", 4, 0, p_swap);
    add_word("OVER", 4, 0, p_over);
    add_word("ROT", 3, 0, p_rot);
    add_word("-ROT", 4, 0, p_mrot);
    add_word("NIP", 3, 0, p_nip);
    add_word("TUCK", 4, 0, p_tuck);
    add_word("2DUP", 4, 0, p_2dup);
    add_word("2DROP", 5, 0, p_2drop);
    add_word("2SWAP", 5, 0, p_2swap);
    add_word("2OVER", 5, 0, p_2over);
    add_word("PICK", 4, 0, p_pick);
    add_word("DEPTH", 5, 0, p_depth);

    add_word(">R", 2, 0, p_tor);
    add_word("R>", 2, 0, p_rfrom);
    add_word("R@", 2, 0, p_rfet);
    add_word("2>R", 3, 0, p_2tor);
    add_word("2R>", 3, 0, p_2rfrom);
    add_word("2R@", 3, 0, p_2rfet);
    add_word("I", 1, 0, p_i);
    add_word("J", 1, 0, p_j);
    add_word("UNLOOP", 6, 0, p_unloop);

    add_word("+", 1, 0, p_add);
    add_word("-", 1, 0, p_sub);
    add_word("*", 1, 0, p_mul);
    add_word("/", 1, 0, p_div);
    add_word("MOD", 3, 0, p_mod);
    add_word("/MOD", 4, 0, p_divmod);
    add_word("U/MOD", 5, 0, p_udivmod);
    add_word("1+", 2, 0, p_1add);
    add_word("1-", 2, 0, p_1sub);
    add_word("2*", 2, 0, p_2mul);
    add_word("2/", 2, 0, p_2div);
    add_word("NEGATE", 6, 0, p_negate);
    add_word("INVERT", 6, 0, p_invert);
    add_word("ABS", 3, 0, p_abs);
    add_word("MIN", 3, 0, p_min);
    add_word("MAX", 3, 0, p_max);
    add_word("AND", 3, 0, p_and);
    add_word("OR", 2, 0, p_or);
    add_word("XOR", 3, 0, p_xor);
    add_word("LSHIFT", 6, 0, p_lshift);
    add_word("RSHIFT", 6, 0, p_rshift);

    add_word("=", 1, 0, p_eq);
    add_word("<>", 2, 0, p_ne);
    add_word("<", 1, 0, p_lt);
    add_word(">", 1, 0, p_gt);
    add_word("<=", 2, 0, p_le);
    add_word(">=", 2, 0, p_ge);
    add_word("U<", 2, 0, p_ult);
    add_word("U>", 2, 0, p_ugt);
    add_word("0=", 2, 0, p_0eq);
    add_word("0<>", 3, 0, p_0ne);
    add_word("0<", 2, 0, p_0lt);
    add_word("0>", 2, 0, p_0gt);
    add_word("0<=", 3, 0, p_0le);
    add_word("0>=", 3, 0, p_0ge);

    add_word("@", 1, 0, p_fetch);
    add_word("!", 1, 0, p_store);
    add_word("2@", 2, 0, p_2fetch);
    add_word("2!", 2, 0, p_2store);
    add_word("+!", 2, 0, p_addstore);
    add_word("C@", 2, 0, p_cfetch);
    add_word("C!", 2, 0, p_cstore);
    add_word("CELLS", 5, 0, p_cells);
    add_word("CELL+", 5, 0, p_cellp);
    add_word("CHAR+", 5, 0, p_charp);
    add_word("CHARS", 5, 0, p_noop);
    add_word("COUNT", 5, 0, p_count);

    add_word("HERE", 4, 0, p_here);
    add_word("ALLOT", 5, 0, p_allot);
    add_word("C,", 2, 0, p_ccomma);
    add_word(",", 1, 0, p_comma);
    add_word("ALIGN", 5, 0, p_align);
    add_word("ALIGNED", 7, 0, p_aligned);

    add_word("CMOVE", 5, 0, p_cmove);
    add_word("FILL", 4, 0, p_fill);
    add_word("ERASE", 5, 0, p_erase);
    add_word("COMPARE", 7, 0, p_compare);
    add_word("/STRING", 7, 0, p_slashstr);

    add_word("PAD", 3, 0, p_pad);
    add_word("EMIT", 4, 0, p_emit);
    add_word("TYPE", 4, 0, p_type);
    add_word("CR", 2, 0, p_cr);
    add_word("SPACE", 5, 0, p_space);
    add_word(".", 1, 0, p_dot);
    add_word("HEX", 3, 0, p_hex);
    add_word("DECIMAL", 7, 0, p_decimal);
    add_word("BASE", 4, 0, p_base);
    add_word("ARGC", 4, 0, p_argc);
    add_word("ARGV", 4, 0, p_argv);
    add_word("BYE", 3, 0, p_bye);
    add_word("ABORT", 5, 0, p_abort);

    add_word("<#", 2, 0, p_ltsharp);
    add_word("HOLD", 4, 0, p_hold);
    add_word("#", 1, 0, p_sharp);
    add_word("#S", 2, 0, p_sharps);
    add_word("#>", 2, 0, p_sharpgt);
    add_word("S>D", 3, 0, p_stod);

    add_word("ALLOCATE", 8, 0, p_allocate);
    add_word("FREE", 4, 0, p_free);
    add_word("RESIZE", 6, 0, p_resize);
    add_word("OPEN-FILE", 9, 0, p_openfile);
    add_word("CREATE-FILE", 11, 0, p_createfile);
    add_word("CLOSE-FILE", 10, 0, p_closefile);
    add_word("READ-FILE", 9, 0, p_readfile);
    add_word("WRITE-FILE", 10, 0, p_writefile);
    add_word("SYSTEM", 6, 0, p_system);
    add_word("BIN", 3, 0, p_noop);

    add_word("PARSE", 5, 0, p_parse);
    add_word("PARSE-NAME", 10, 0, p_parsename);
    add_word("REFILL", 6, 0, p_refill);
    add_word("EXECUTE-PARSING", 15, 0, p_execparsing);
    add_word("INCLUDE", 7, 0, p_include);
    add_word("EXECUTE", 7, 0, p_execute);

    add_word(":", 1, 0, p_colon);
    add_word(";", 1, FLG_IMMED, p_semi);
    add_word("IMMEDIATE", 9, FLG_IMMED, p_immed);
    add_word("[", 1, FLG_IMMED, p_lbrac);
    add_word("]", 1, 0, p_rbrac);
    add_word("EXIT", 4, FLG_IMMED, p_exit);
    add_word("RECURSE", 7, FLG_IMMED, p_recurse);

    add_word("CONSTANT", 8, 0, p_const_def);
    add_word("CREATE", 6, 0, p_create_def);
    add_word("VARIABLE", 8, 0, p_var_def);
    add_word("VALUE", 5, 0, p_value_def);
    add_word("TO", 2, FLG_IMMED, p_to);
    add_word("DEFER", 5, 0, p_defer_def);
    add_word("IS", 2, FLG_IMMED, p_is);
    add_word("'", 1, 0, p_tick);
    add_word("[']", 3, FLG_IMMED, p_btick);
    add_word("[CHAR]", 6, FLG_IMMED, p_bchar);
    add_word("CHAR", 4, 0, p_char);
    (void)p_defer_at;

    add_word("\\", 1, FLG_IMMED, p_backslash);
    add_word("--#", 3, FLG_IMMED, p_backslash);
    add_word("(", 1, FLG_IMMED, p_paren);
    add_word("(:", 2, FLG_IMMED, p_paren);
    add_word("S\"", 2, FLG_IMMED, p_squote);
    add_word(".\"", 2, FLG_IMMED, p_dotquote);
    add_word("LITERAL", 7, FLG_IMMED, p_literal);
    add_word("SLITERAL", 8, FLG_IMMED, p_sliteral);

    add_word("IF", 2, FLG_IMMED, p_if);
    add_word("ELSE", 4, FLG_IMMED, p_else);
    add_word("THEN", 4, FLG_IMMED, p_then);
    add_word("BEGIN", 5, FLG_IMMED, p_begin);
    add_word("WHILE", 5, FLG_IMMED, p_while);
    add_word("REPEAT", 6, FLG_IMMED, p_repeat);
    add_word("UNTIL", 5, FLG_IMMED, p_until);
    add_word("AGAIN", 5, FLG_IMMED, p_again);
    add_word("DO", 2, FLG_IMMED, p_do);
    add_word("?DO", 3, FLG_IMMED, p_qdo);
    add_word("LOOP", 4, FLG_IMMED, p_loop);
    add_word("+LOOP", 5, FLG_IMMED, p_ploop);
    add_word("LEAVE", 5, FLG_IMMED, p_leave);
    add_word("CASE", 4, FLG_IMMED, p_case);
    add_word("OF", 2, FLG_IMMED, p_of);
    add_word("ENDOF", 5, FLG_IMMED, p_endof);
    add_word("ENDCASE", 7, FLG_IMMED, p_endcase);

    add_word("[DEFINED]", 9, FLG_IMMED, p_defined);
    add_word("[UNDEFINED]", 11, FLG_IMMED, p_undefined);
    add_word("[IF]", 4, FLG_IMMED, p_bif);
    add_word("[ELSE]", 6, FLG_IMMED, p_belse);
    add_word("[THEN]", 6, FLG_IMMED, p_noop);

    Word *w;
    w = add_word("TRUE", 4, 0, p_const); w->param = -1;
    w = add_word("FALSE", 5, 0, p_const); w->param = 0;
    w = add_word("R/O", 3, 0, p_const); w->param = 0;
    w = add_word("W/O", 3, 0, p_const); w->param = 1;
    w = add_word("R/W", 3, 0, p_const); w->param = 2;
}

int main(int argc, char **argv) {
    mem_base = (uint8_t *)calloc(1, MEM_SIZE);
    if (!mem_base) return 1;
    g_argc_cell = (cell_t)argc;
    g_argv_cell = (cell_t)(uintptr_t)argv;
    init_prims();

    for (int i = 1; i < argc; i++) {
        if (strcmp(argv[i], "-e") == 0 && i + 1 < argc) {
            i++;
            src_addr_var = (cell_t)(uintptr_t)argv[i];
            src_len_var = (cell_t)strlen(argv[i]);
            in_var = 0;
            cur_fp = NULL;
            interpret_loop();
        } else {
            include_file_path(argv[i], (int)strlen(argv[i]));
        }
    }
    return 0;
}
