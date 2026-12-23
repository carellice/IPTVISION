package com.carellice.iptvision.ui

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.automirrored.filled.Sort
import androidx.compose.material.icons.filled.Check
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.MenuDefaults
import com.carellice.iptvision.ListSort
import com.carellice.iptvision.Section
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.carellice.iptvision.AppViewModel
import kotlinx.coroutines.delay

/** Il riquadro da cui riprendere il focus col telecomando (categoria appena chiusa, canale in onda…). */
@Composable
internal fun Modifier.initialFocus(enabled: Boolean, tv: Boolean): Modifier {
    if (!enabled || !tv) return this
    val fr = remember { FocusRequester() }
    LaunchedEffect(Unit) { delay(80); runCatching { fr.requestFocus() } }
    return focusRequester(fr)
}

@Composable
internal fun SortButton(vm: AppViewModel, section: Section, compact: Boolean) {
    var open by remember { mutableStateOf(false) }
    val current = vm.sortOf(section)
    Box {
        Row(
            Modifier.tvClickable(shape = RoundedCornerShape(10.dp)) { open = true }.padding(horizontal = 12.dp, vertical = 9.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Icon(Icons.AutoMirrored.Filled.Sort, "Ordina", tint = C.Text2, modifier = Modifier.size(18.dp))
            if (!compact) { HSpace(8.dp); Text(current.label, color = C.Text, fontSize = 13.sp, maxLines = 1) }
        }
        DropdownMenu(expanded = open, onDismissRequest = { open = false }, containerColor = C.Panel) {
            Text("Ordina per", color = C.Text3, fontSize = 12.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp))
            ListSort.optionsFor(section).forEach { s ->
                DropdownMenuItem(
                    text = { Text(s.label, color = if (s == current) C.Accent2 else C.Text) },
                    leadingIcon = { if (s == current) Icon(Icons.Default.Check, null, tint = C.Accent2) else Box(Modifier.size(24.dp)) },
                    onClick = { vm.setSort(section, s); open = false },
                    colors = MenuDefaults.itemColors(),
                )
            }
        }
    }
}
