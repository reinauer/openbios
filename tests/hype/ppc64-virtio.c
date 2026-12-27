// SPDX-License-Identifier: GPL-2.0
/* pSeries does not enumerate generic platform devices under the root. */
#include <linux/init.h>
#include <linux/of.h>
#include <linux/of_platform.h>

static int __init hype_virtio_init(void)
{
	struct device_node *node;

	for_each_compatible_node(node, NULL, "virtio,mmio")
		of_platform_device_create(node, NULL, NULL);
	return 0;
}
arch_initcall(hype_virtio_init);
