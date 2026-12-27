/* Big-endian sun4v machine description for a single T1 strand.
 * Node links count 16-byte elements. String offsets are in bytes. */
	.section ".rodata"
	.balign 16
mdesc:
	.word 0x10000, names-nodes, strings-names, md_end-strings

	.macro field tag, key
	.byte \tag, \key\()_end-\key-1
	.half 0
	.word \key-names
	.endm
	.macro number key, value
	field 0x76, \key
	.xword \value
	.endm
	.macro string key, value
	field 0x73, \key
	.word \value\()_end-\value, \value-strings
	.endm
	.macro end_node
	.byte 0x45
	.skip 15
	.endm
nodes:
	field 0x4e, md_platform
	.xword (cpu_node-nodes)/16
	string md_banner, banner
	string md_name, model
	number md_stick, 100000000
	number md_max, 1
	number md_mac, 0x020000000001
	end_node
cpu_node:
	field 0x4e, md_cpu
	.xword (list_end-nodes)/16
	number md_id, 0
	number md_clock, 100000000
	number md_pages, 0xf
	number md_tsbs, 2
	end_node
list_end:
	.skip 16
names:
md_platform: .asciz "platform"
md_platform_end:
md_banner: .asciz "banner-name"
md_banner_end:
md_name: .asciz "name"
md_name_end:
md_stick: .asciz "stick-frequency"
md_stick_end:
md_max: .asciz "max-cpus"
md_max_end:
md_mac: .asciz "mac-address"
md_mac_end:
md_cpu: .asciz "cpu"
md_cpu_end:
md_id: .asciz "id"
md_id_end:
md_clock: .asciz "clock-frequency"
md_clock_end:
md_pages: .asciz "mmu-page-size-list"
md_pages_end:
md_tsbs: .asciz "mmu-max-#tsbs"
md_tsbs_end:
	.balign 16
strings:
banner: .asciz "OF Hype Niagara"
banner_end:
model: .asciz "OF-Hype,sun4v"
model_end:
	.balign 16
md_end:
	.previous
