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
#include <QKeySequence>
#include <QMenu>
#include <QPixmap>
#include <atomic>
#include <iostream>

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

FrameBufferWidget::FrameBufferWidget(QWidget *parent)
	: QWidget(parent)
	, buffer(sizex, sizey, QImage::Format_Indexed8)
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
	for (int i = 16; i < 256; i++) {
		color[i][0] = static_cast<unsigned char>(i);
		color[i][1] = static_cast<unsigned char>(i);
		color[i][2] = static_cast<unsigned char>(i);
	}
	for (int i = 0; i < 256; i++)
		buffer.setColor(i, qRgb(color[i][0], color[i][1], color[i][2]));

	buffer.fill(0);

	updatetimer = new QTimer(this);
	connect(updatetimer, &QTimer::timeout, this,
		QOverload<>::of(&QWidget::update));
	updatetimer->start(50);

	setMouseTracking(true);
}

unsigned char *FrameBufferWidget::getFrameBuffer()
{
	return buffer.bits();
}

void FrameBufferWidget::paintEvent(QPaintEvent *event)
{
	(void)event;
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

void FrameBufferWidget::keyPressEvent(QKeyEvent *event)
{
	const QString text = event->text();
	if (!text.isEmpty()) {
		std::cout << " key '" << text.toStdString() << "' pressed"
			  << std::endl;
	}
}
