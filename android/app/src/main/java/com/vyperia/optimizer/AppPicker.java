package com.vyperia.optimizer;

import android.app.AlertDialog;
import android.content.res.ColorStateList;
import android.text.Editable;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.WindowManager;
import android.widget.BaseAdapter;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ListView;
import android.widget.TextView;
import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.function.Consumer;

/** Searchable, recycled list for installed packages, with icon, label and exact package identifier. */
final class AppPicker {
    private AppPicker(){}
    static void single(MainActivity ui,String title,List<OptimizerState.App> apps,Consumer<OptimizerState.App> picked){
        show(ui,title,apps,1,false,list->picked.accept(list.get(0)));
    }
    static void multiple(MainActivity ui,String title,List<OptimizerState.App> apps,int max,Consumer<List<OptimizerState.App>> picked){
        show(ui,title,apps,max,true,picked);
    }
    private static void show(MainActivity ui,String title,List<OptimizerState.App> apps,int max,boolean multi,Consumer<List<OptimizerState.App>> picked){
        LinearLayout form=ui.column();
        form.setPadding(ui.dp(17),ui.dp(4),ui.dp(17),ui.dp(6));
        EditText search=ui.searchField("Search app or package","Search installed apps","");
        ui.push(form,search);
        TextView status=ui.text("",12,ui.muted,false);
        ui.gap(form,8);ui.push(form,status);
        ui.gap(form,5);
        ListView list=new ListView(ui);
        list.setDivider(null);
        list.setItemsCanFocus(false);
        list.setClipToPadding(false);
        int height=Math.max(146,Math.min(420,(int)(ui.getResources().getConfiguration().screenHeightDp*.42f)));
        form.addView(list,new LinearLayout.LayoutParams(-1,ui.dp(height)));
        Set<String> selected=new LinkedHashSet<>();
        Adapter adapter=new Adapter(ui,apps,selected,multi);
        list.setAdapter(adapter);
        Runnable counts=()->status.setText(adapter.getCount()+" matching apps"+(multi?"  /  "+selected.size()+" of "+max+" selected":""));
        counts.run();
        AlertDialog.Builder builder=ui.dialogBuilder().setTitle(title).setView(form).setNegativeButton("Cancel",null);
        if(multi)builder.setPositiveButton("Review",null);
        AlertDialog dialog=builder.create();
        search.addTextChangedListener(new TextWatcher(){
            @Override public void beforeTextChanged(CharSequence s,int start,int count,int after){}
            @Override public void onTextChanged(CharSequence s,int start,int before,int count){adapter.filter(s.toString());counts.run();}
            @Override public void afterTextChanged(Editable s){}
        });
        list.setOnItemClickListener((parent,view,index,id)->{
            OptimizerState.App app=adapter.getItem(index);
            if(!multi){dialog.dismiss(); List<OptimizerState.App> result=new ArrayList<>();result.add(app);picked.accept(result);return;}
            if(selected.contains(app.pkg()))selected.remove(app.pkg());
            else if(selected.size()<max)selected.add(app.pkg());
            else {status.setText("Maximum "+max+" apps. Deselect one to add another.");return;}
            adapter.notifyDataSetChanged();counts.run();
        });
        dialog.getWindow().setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE|WindowManager.LayoutParams.SOFT_INPUT_STATE_ALWAYS_HIDDEN);
        form.setFocusableInTouchMode(true);form.requestFocus();
        dialog.show();ui.styleDialog(dialog);
        if(multi)dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v->{
            if(selected.isEmpty()){status.setText("Select at least one app.");return;}
            List<OptimizerState.App> result=new ArrayList<>();
            for(OptimizerState.App app:apps)if(selected.contains(app.pkg()))result.add(app);
            dialog.dismiss();picked.accept(result);
        });
    }
    static void confirm(MainActivity ui,String title,String message,String yes,List<OptimizerState.App> apps,Runnable action){
        LinearLayout form=ui.column();form.setPadding(ui.dp(17),ui.dp(4),ui.dp(17),ui.dp(6));
        ui.push(form,ui.text(message,14,ui.text,false));ui.gap(form,8);
        ListView list=new ListView(ui);list.setDivider(null);list.setItemsCanFocus(false);
        list.setAdapter(new Adapter(ui,apps,new LinkedHashSet<>(),false));
        int max=Math.max(130,Math.min(330,(int)(ui.getResources().getConfiguration().screenHeightDp*.32f)));
        form.addView(list,new LinearLayout.LayoutParams(-1,ui.dp(Math.min(max,Math.max(68,apps.size()*68)))));
        ui.dialogBuilder().setTitle(title).setView(form).setNegativeButton("Cancel",null)
                .setPositiveButton(yes,(dialog,which)->action.run()).show();
    }
    private static final class Adapter extends BaseAdapter {
        final MainActivity ui;
        final List<OptimizerState.App> all,visible=new ArrayList<>();
        final Set<String> selected;final boolean multi;
        Adapter(MainActivity ui,List<OptimizerState.App> all,Set<String> selected,boolean multi){
            this.ui=ui;this.all=new ArrayList<>(all);this.selected=selected;this.multi=multi;filter("");
        }
        void filter(String query){
            String q=query.trim().toLowerCase(Locale.ROOT);
            visible.clear();
            for(OptimizerState.App app:all)if((app.name+" "+app.pkg()).toLowerCase(Locale.ROOT).contains(q))visible.add(app);
            notifyDataSetChanged();
        }
        @Override public int getCount(){return visible.size();}
        @Override public OptimizerState.App getItem(int position){return visible.get(position);}
        @Override public long getItemId(int position){return position;}
        @Override public View getView(int position,View convert,ViewGroup parent){
            Holder h;
            if(convert==null){
                h=new Holder(ui,multi);convert=h.row;convert.setTag(h);
            }else h=(Holder)convert.getTag();
            OptimizerState.App app=getItem(position);
            ui.bindAppIcon(h.icon,app.pkg(),42);
            h.name.setText(app.name);h.pkg.setText(app.pkg());
            if(h.check!=null)h.check.setChecked(selected.contains(app.pkg()));
            h.row.setContentDescription(app.name+", "+app.pkg()+(multi?(selected.contains(app.pkg())?", selected":", not selected"):""));
            return convert;
        }
    }
    private static final class Holder {
        final LinearLayout row; final ImageView icon;final TextView name,pkg; final CheckBox check;
        Holder(MainActivity ui,boolean multi){
            row=new LinearLayout(ui);row.setGravity(Gravity.CENTER_VERTICAL);
            row.setPadding(ui.dp(8),ui.dp(8),ui.dp(5),ui.dp(8));row.setMinimumHeight(ui.dp(64));
            icon=new ImageView(ui);
            row.addView(icon,new LinearLayout.LayoutParams(ui.dp(42),ui.dp(42)));
            View gap=new View(ui);row.addView(gap,new LinearLayout.LayoutParams(ui.dp(10),1));
            LinearLayout words=ui.column();
            name=ui.text("",14,ui.text,true);name.setMaxLines(2);ui.push(words,name);
            ui.gap(words,3);pkg=ui.text("",11,ui.muted,false);pkg.setMaxLines(2);ui.push(words,pkg);
            row.addView(words,new LinearLayout.LayoutParams(0,-2,1));
            if(multi){
                check=new CheckBox(ui);check.setButtonTintList(ColorStateList.valueOf(ui.accentColor()));
                check.setClickable(false);check.setFocusable(false);
                check.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
                row.addView(check,new LinearLayout.LayoutParams(ui.dp(42),ui.dp(48)));
            }else check=null;
        }
    }
}
