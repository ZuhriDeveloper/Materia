package com.materia.pos.ui

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.CardColors
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color

// Same palette as MateriaTheme.cs in the web client. Tertiary carries its "success" green.
private val LightColors = lightColorScheme(
    primary = Color(0xFF3B6FD4),
    onPrimary = Color.White,
    primaryContainer = Color(0xFFDCE7FB),
    onPrimaryContainer = Color(0xFF1E3A78),
    secondary = Color(0xFF64748B),
    secondaryContainer = Color(0xFFDCE7FB),
    onSecondaryContainer = Color(0xFF1E3A78),
    tertiary = Color(0xFF15803D),
    onTertiary = Color.White,
    background = Color(0xFFF1F5F9),
    onBackground = Color(0xFF1E293B),
    surface = Color(0xFFF1F5F9),
    onSurface = Color(0xFF1E293B),
    surfaceVariant = Color(0xFFE2E8F0),
    onSurfaceVariant = Color(0xFF526075),
    surfaceContainerLowest = Color.White,
    surfaceContainerLow = Color.White,
    surfaceContainer = Color.White,
    surfaceContainerHigh = Color.White,
    surfaceContainerHighest = Color(0xFFE2E8F0),
    outline = Color(0xFF94A3B8),
    outlineVariant = Color(0xFFE2E8F0),
    error = Color(0xFFDC2626),
)

private val DarkColors = darkColorScheme(
    primary = Color(0xFF6B96E8),
    onPrimary = Color(0xFF0F172A),
    primaryContainer = Color(0xFF2A4378),
    onPrimaryContainer = Color(0xFFDCE7FB),
    secondary = Color(0xFF94A3B8),
    secondaryContainer = Color(0xFF2A4378),
    onSecondaryContainer = Color(0xFFDCE7FB),
    tertiary = Color(0xFF22C55E),
    onTertiary = Color(0xFF052E16),
    background = Color(0xFF0F172A),
    onBackground = Color(0xFFE2E8F0),
    surface = Color(0xFF0F172A),
    onSurface = Color(0xFFE2E8F0),
    surfaceVariant = Color(0xFF334155),
    onSurfaceVariant = Color(0xFF94A3B8),
    surfaceContainerLowest = Color(0xFF1E293B),
    surfaceContainerLow = Color(0xFF1E293B),
    surfaceContainer = Color(0xFF1E293B),
    surfaceContainerHigh = Color(0xFF1E293B),
    surfaceContainerHighest = Color(0xFF334155),
    outline = Color(0xFF64748B),
    outlineVariant = Color(0xFF334155),
    error = Color(0xFFF87171),
)

@Composable
fun MateriaTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = if (isSystemInDarkTheme()) DarkColors else LightColors,
        content = content,
    )
}

/** Cards that stand out from the page background instead of Material's muted default. */
@Composable
fun raisedCardColors(): CardColors = CardDefaults.cardColors(
    containerColor = MaterialTheme.colorScheme.surfaceContainerLowest,
    contentColor = MaterialTheme.colorScheme.onSurface,
)
