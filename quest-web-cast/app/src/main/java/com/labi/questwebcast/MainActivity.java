package com.labi.questwebcast;

import android.Manifest;
import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.media.projection.MediaProjectionConfig;
import android.media.projection.MediaProjectionManager;
import android.os.Build;
import android.os.Bundle;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.TextView;

public final class MainActivity extends Activity {
    private static final int REQUEST_CAST = 27184;
    private static final int REQUEST_AUDIO = 27185;
    private TextView status;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);

        LinearLayout layout = new LinearLayout(this);
        layout.setOrientation(LinearLayout.VERTICAL);
        layout.setGravity(Gravity.CENTER);
        int padding = dp(28);
        layout.setPadding(padding, padding, padding, padding);

        TextView title = new TextView(this);
        title.setText("Quest Web Cast");
        title.setTextSize(29);
        title.setGravity(Gravity.CENTER);

        status = new TextView(this);
        status.setText("Pulsa iniciar y acepta la captura. El audio saldrá por USB al PC.");
        status.setTextSize(17);
        status.setGravity(Gravity.CENTER);
        status.setPadding(0, dp(24), 0, dp(24));

        Button start = new Button(this);
        start.setText("Iniciar vista web por USB");
        start.setTextSize(18);
        start.setOnClickListener(this::requestCapture);

        Button stop = new Button(this);
        stop.setText("Detener transmisión");
        stop.setOnClickListener(view -> {
            stopService(new Intent(this, CastService.class));
            status.setText("Transmisión detenida.");
        });

        layout.addView(title, new LinearLayout.LayoutParams(-1, -2));
        layout.addView(status, new LinearLayout.LayoutParams(-1, -2));
        layout.addView(start, new LinearLayout.LayoutParams(-1, -2));
        layout.addView(stop, new LinearLayout.LayoutParams(-1, -2));
        setContentView(layout);
    }

    private void requestCapture(View ignored) {
        if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED) {
            launchCaptureRequest();
        } else {
            status.setText("El permiso de audio permite compartir el sonido de las aplicaciones.");
            requestPermissions(new String[]{Manifest.permission.RECORD_AUDIO}, REQUEST_AUDIO);
        }
    }

    @Override
    public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] grantResults) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == REQUEST_AUDIO) launchCaptureRequest();
    }

    private void launchCaptureRequest() {
        MediaProjectionManager manager = (MediaProjectionManager) getSystemService(Context.MEDIA_PROJECTION_SERVICE);
        Intent request = Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE
                ? manager.createScreenCaptureIntent(MediaProjectionConfig.createConfigForDefaultDisplay())
                : manager.createScreenCaptureIntent();
        status.setText("Confirma compartir la pantalla en el aviso del Quest.");
        startActivityForResult(request, REQUEST_CAST);
    }

    @Override
    @SuppressWarnings("deprecation")
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode != REQUEST_CAST) return;
        if (resultCode != RESULT_OK || data == null) {
            status.setText("Debes aprobar la captura para poder transmitir.");
            return;
        }

        Intent service = new Intent(this, CastService.class);
        service.putExtra(CastService.EXTRA_RESULT_CODE, resultCode);
        service.putExtra(CastService.EXTRA_RESULT_DATA, data);
        startForegroundService(service);
        status.setText("Captura autorizada. Vuelve a la aplicación que quieres mostrar.");
    }

    private int dp(int value) {
        return Math.round(value * getResources().getDisplayMetrics().density);
    }
}
