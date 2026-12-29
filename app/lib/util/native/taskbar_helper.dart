import 'package:flutter/material.dart';
import 'package:localsend_app/util/native/macos_channel.dart';
import 'package:localsend_app/util/native/platform_check.dart';
import 'package:localsend_isolates/model/session_status.dart';

enum TaskbarIcon { regular, error, success }

class TaskbarHelper {
  static final _isMacos = checkPlatform([TargetPlatform.macOS]);
  static int? _lastProgressPercent;

  static Future<void> clearProgressBar() async {
    _lastProgressPercent = null;
    if (_isMacos) {
      await updateDockProgress(1.0);
    }
  }

  static Future<void> setProgressBar(int progress, int total) async {
    if (total > 0 && total != double.maxFinite.toInt()) {
      final (digestedProgress, digestedTotal) = _scaleRange(progress, total);
      if (_lastProgressPercent == digestedProgress) {
        return;
      }
      _lastProgressPercent = digestedProgress;
      try {
        if (_isMacos) {
          await updateDockProgress(digestedProgress / digestedTotal);
        }
      } catch (_) {
        _lastProgressPercent = null;
        rethrow;
      }
    } else {
      _lastProgressPercent = null;
    }
  }

  static Future<void> setTaskbarIcon(TaskbarIcon icon) async {
    if (_isMacos) {
      await setDockIcon(icon);
    }
  }

  static Future<void> visualizeStatus(SessionStatus? status) async {
    // macOS handling
    switch (status) {
      case SessionStatus.finished:
        await TaskbarHelper.setTaskbarIcon(TaskbarIcon.success);
        break;
      case SessionStatus.declined:
      case SessionStatus.recipientBusy:
      case SessionStatus.finishedWithErrors:
      case SessionStatus.canceledBySender:
      case SessionStatus.canceledByReceiver:
        await TaskbarHelper.setTaskbarIcon(TaskbarIcon.error);
        break;
      default:
        await TaskbarHelper.setTaskbarIcon(TaskbarIcon.regular);
    }
  }
}

(int, int) _scaleRange(int progress, int total) {
  final percentage = progress / total;
  return ((percentage * 100).toInt(), 100);
}
