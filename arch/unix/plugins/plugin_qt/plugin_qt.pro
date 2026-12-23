# tag: qmake6 project file for OpenBIOS Qt 6 plugin
#
# Copyright (C) 2003-2026 Stefan Reinauer
#
# See the file "COPYING" for further information about
# the copyright and warranty status of this work.

TEMPLATE    = lib
QT         += core gui widgets
CONFIG     += plugin c++17 warn_on release
TARGET      = plugin_qt
DESTDIR     = qbuild
OBJECTS_DIR = qbuild
MOC_DIR     = qbuild

INCLUDEPATH += $$PWD $$OUT_PWD/qbuild $$(TOPDIR)/include $$(ABSOINC)

macx {
	QMAKE_LFLAGS_PLUGIN += -undefined dynamic_lookup
}

HEADERS = $$PWD/plugin_qt.h
SOURCES = $$PWD/plugin_qt.cpp $$PWD/qt_main.cpp
