/* tag: qt6 plugin framebuffer class description
 *
 * Copyright (C) 2003-2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef OPENBIOS_PLUGIN_QT_H
#define OPENBIOS_PLUGIN_QT_H

#include <QApplication>
#include <QImage>
#include <QKeyEvent>
#include <QMenuBar>
#include <QMessageBox>
#include <QPainter>
#include <QStatusBar>
#include <QTimer>
#include <QWidget>

class FrameBufferWidget : public QWidget {
	Q_OBJECT
public:
	static constexpr int kWidth = 640;
	static constexpr int kHeight = 480;

	explicit FrameBufferWidget(unsigned char *external_fb,
				   QWidget *parent = nullptr);
	unsigned char *getFrameBuffer();

public slots:
	void quit();
	void about();
	void aboutQt();

private:
	QImage buffer;
	QMenuBar *menu;
	QTimer *updatetimer;

protected:
	void paintEvent(QPaintEvent *event) override;
	void keyPressEvent(QKeyEvent *event) override;
	void closeEvent(QCloseEvent *event) override;
};

void plugin_qt_set_palette_entry(uint8_t idx, uint8_t r, uint8_t g, uint8_t b);
int plugin_qt_poll_key(void);

#endif /* OPENBIOS_PLUGIN_QT_H */
