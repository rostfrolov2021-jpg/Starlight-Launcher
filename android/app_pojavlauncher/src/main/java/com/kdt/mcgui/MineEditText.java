package com.kdt.mcgui;

import android.content.*;
import android.util.*;
import android.graphics.*;
import android.widget.EditText;

public class MineEditText extends androidx.appcompat.widget.AppCompatEditText {
	public MineEditText(Context ctx) {
		super(ctx);
		init();
	}

	public MineEditText(Context ctx, AttributeSet attrs) {
		super(ctx, attrs);
		init();
	}

	public void init() {
		setSupportBackgroundTintList(null);
		setBackgroundTintList(null);
		setBackgroundResource(net.kdt.pojavlaunch.R.drawable.starlight_input);
		setMinHeight((int) (48 * getResources().getDisplayMetrics().density));
	}
}
