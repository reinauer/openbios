/* tag: qt6 plugin framebuffer class
 *
 * Copyright (C) 2003-2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "plugin_qt.h"
#include "logo.xpm"

#include <QAction>
#include <QCloseEvent>
#include <QKeySequence>
#include <QMenu>
#include <QPixmap>
#include <atomic>
#include <cstdint>
#include <mutex>
#include <queue>

extern std::atomic<int> gui_running;
extern "C" {
extern volatile int interruptforth;
}

static constexpr int sizex = 640;
static constexpr int sizey = 480;

static unsigned char color[256][3] = {
	{ 0x00, 0x00, 0x00 },
	{ 0x00, 0x00, 0xaa },
	{ 0x00, 0xaa, 0x00 },
	{ 0x00, 0xaa, 0xaa },
	{ 0xaa, 0x00, 0x00 },
	{ 0xaa, 0x00, 0xaa },
	{ 0xaa, 0x55, 0x00 },
	{ 0xaa, 0xaa, 0xaa },
	{ 0x55, 0x55, 0x55 },
	{ 0x55, 0x55, 0xff },
	{ 0x55, 0xff, 0x55 },
	{ 0x55, 0xff, 0xff },
	{ 0xff, 0x55, 0x55 },
	{ 0xff, 0x55, 0xff },
	{ 0xff, 0xff, 0x55 },
	{ 0xff, 0xff, 0xff },
};

static std::mutex palette_mutex;
static std::atomic<bool> palette_dirty{false};

static std::mutex key_mutex;
static std::queue<uint8_t> key_queue;

static void push_key_byte(uint8_t ch)
{
	std::lock_guard<std::mutex> lock(key_mutex);
	if (key_queue.size() < 256)
		key_queue.push(ch);
}

static void push_key_seq(const char *s)
{
	std::lock_guard<std::mutex> lock(key_mutex);
	while (*s && key_queue.size() < 256)
		key_queue.push(static_cast<uint8_t>(*s++));
}

void plugin_qt_set_palette_entry(uint8_t idx, uint8_t r, uint8_t g, uint8_t b)
{
	std::lock_guard<std::mutex> lock(palette_mutex);
	color[idx][0] = r;
	color[idx][1] = g;
	color[idx][2] = b;
	palette_dirty.store(true, std::memory_order_release);
}

int plugin_qt_poll_key(void)
{
	std::lock_guard<std::mutex> lock(key_mutex);
	if (key_queue.empty())
		return -1;
	uint8_t ch = key_queue.front();
	key_queue.pop();
	return static_cast<int>(ch);
}

FrameBufferWidget::FrameBufferWidget(unsigned char *external_fb, QWidget *parent)
	: QWidget(parent)
	, buffer(external_fb, sizex, sizey, sizex, QImage::Format_Indexed8)
{
	setWindowTitle(QStringLiteral("OpenBIOS"));
	setWindowIcon(QPixmap(logo));

	menu = new QMenuBar(this);

	QMenu *file = menu->addMenu(QStringLiteral("&File"));
	QAction *quitAct = file->addAction(QStringLiteral("E&xit"));
	quitAct->setShortcut(QKeySequence(Qt::CTRL | Qt::Key_Q));
	connect(quitAct, &QAction::triggered, this, &FrameBufferWidget::quit);

	QMenu *help = menu->addMenu(QStringLiteral("&Help"));
	QAction *aboutAct = help->addAction(QStringLiteral("&About OpenBIOS"));
	aboutAct->setShortcut(QKeySequence(Qt::CTRL | Qt::Key_H));
	connect(aboutAct, &QAction::triggered, this, &FrameBufferWidget::about);

	QAction *aboutQtAct = help->addAction(QStringLiteral("About &Qt"));
	connect(aboutQtAct, &QAction::triggered, this, &FrameBufferWidget::aboutQt);

	const int menuHeight = menu->sizeHint().height();
	menu->setGeometry(0, 0, sizex, menuHeight);
	setFixedSize(sizex, sizey + menuHeight);

	buffer.setColorCount(256);
	{
		std::lock_guard<std::mutex> lock(palette_mutex);
		for (int i = 16; i < 256; i++) {
			if (color[i][0] == 0 && color[i][1] == 0 && color[i][2] == 0) {
				color[i][0] = static_cast<unsigned char>(i);
				color[i][1] = static_cast<unsigned char>(i);
				color[i][2] = static_cast<unsigned char>(i);
			}
		}
		for (int i = 0; i < 256; i++)
			buffer.setColor(i, qRgb(color[i][0], color[i][1], color[i][2]));
		palette_dirty.store(false, std::memory_order_release);
	}

	updatetimer = new QTimer(this);
	connect(updatetimer, &QTimer::timeout, this,
		QOverload<>::of(&QWidget::update));
	updatetimer->start(33);

	setFocusPolicy(Qt::StrongFocus);
	setMouseTracking(true);
}

unsigned char *FrameBufferWidget::getFrameBuffer()
{
	return buffer.bits();
}

void FrameBufferWidget::paintEvent(QPaintEvent *event)
{
	(void)event;
	if (palette_dirty.exchange(false, std::memory_order_acq_rel)) {
		std::lock_guard<std::mutex> lock(palette_mutex);
		for (int i = 0; i < 256; i++)
			buffer.setColor(i, qRgb(color[i][0], color[i][1], color[i][2]));
	}
	QPainter p(this);
	p.drawImage(0, menu->height(), buffer, 0, 0, sizex, sizey);
}

void FrameBufferWidget::about()
{
	QMessageBox::about(this, QStringLiteral("About OpenBIOS"),
			   QStringLiteral(
				   "Welcome to OpenBIOS\n"
				   "IEEE 1275-1994 Open Firmware implementation\n\n"
				   "written by Stefan Reinauer\n\n"
				   "https://www.openbios.org/\n"));
}

void FrameBufferWidget::aboutQt()
{
	QMessageBox::aboutQt(this, QStringLiteral("OpenBIOS"));
}

void FrameBufferWidget::quit()
{
	gui_running.store(0);
	interruptforth = 1;
	QApplication::quit();
}

void FrameBufferWidget::closeEvent(QCloseEvent *event)
{
	gui_running.store(0);
	interruptforth = 1;
	QWidget::closeEvent(event);
}

void FrameBufferWidget::keyPressEvent(QKeyEvent *event)
{
	switch (event->key()) {
	case Qt::Key_Return:
	case Qt::Key_Enter:
		push_key_byte('\r');
		return;
	case Qt::Key_Backspace:
		push_key_byte(0x08);
		return;
	case Qt::Key_Delete:
		push_key_byte(0x7f);
		return;
	case Qt::Key_Tab:
		push_key_byte('\t');
		return;
	case Qt::Key_Escape:
		push_key_byte(0x1b);
		return;
	case Qt::Key_Up:
		push_key_seq("\x1b[A");
		return;
	case Qt::Key_Down:
		push_key_seq("\x1b[B");
		return;
	case Qt::Key_Right:
		push_key_seq("\x1b[C");
		return;
	case Qt::Key_Left:
		push_key_seq("\x1b[D");
		return;
	case Qt::Key_Home:
		push_key_byte(0x01);
		return;
	case Qt::Key_End:
		push_key_byte(0x05);
		return;
	default:
		break;
	}

	const QString text = event->text();
	if (!text.isEmpty()) {
		const QByteArray bytes = text.toLatin1();
		for (char c : bytes)
			push_key_byte(static_cast<uint8_t>(c));
	}
}
