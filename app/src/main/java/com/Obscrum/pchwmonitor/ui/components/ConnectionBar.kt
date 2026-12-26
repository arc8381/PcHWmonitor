package com.Obscrum.pchwmonitor.ui.components

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.Obscrum.pchwmonitor.data.network.ConnectionState
import com.Obscrum.pchwmonitor.ui.theme.ConnectedGreen
import com.Obscrum.pchwmonitor.ui.theme.ErrorRed
import com.Obscrum.pchwmonitor.ui.theme.WarningAmber

@Composable
fun ConnectionBar(
    state: ConnectionState,
    serverName: String?,
    labelConnecting: String,
    labelConnected: String,
    labelDisconnected: String,
    modifier: Modifier = Modifier,
) {
    val (color, label) = when (state) {
        ConnectionState.CONNECTED -> ConnectedGreen to labelConnected
        ConnectionState.CONNECTING -> WarningAmber to labelConnecting
        ConnectionState.DISCONNECTED -> ErrorRed to labelDisconnected
    }
    Column(
        modifier = modifier
            .fillMaxWidth()
            .padding(start = 24.dp, end = 24.dp, top = 40.dp, bottom = 20.dp),
    ) {
        Text(
            text = if (serverName.isNullOrBlank()) label else serverName,
            style = MaterialTheme.typography.displaySmall,
            fontWeight = FontWeight.Bold,
        )
        Row(
            verticalAlignment = Alignment.CenterVertically,
            modifier = Modifier.padding(top = 6.dp),
        ) {
            androidx.compose.foundation.layout.Box(
                modifier = Modifier
                    .padding(end = 8.dp)
                    .size(8.dp)
                    .background(color, CircleShape),
            )
            Text(
                text = label,
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}
