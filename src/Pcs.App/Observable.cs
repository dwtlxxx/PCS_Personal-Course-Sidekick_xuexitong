using System;
using System.ComponentModel;
using System.Windows.Forms;

namespace Pcs {
 public class Observable : INotifyPropertyChanged {
  public event PropertyChangedEventHandler PropertyChanged;
  protected void Raise(string name) {
   var h = PropertyChanged;
   if (h != null) h(this, new PropertyChangedEventArgs(name));
  }
  protected bool Set<T>(ref T field, T value, string name) {
   if (Equals(field, value)) return false;
   field = value;
   Raise(name);
   return true;
  }
 }

 public sealed class Command {
  readonly Action action;
  readonly Func<bool> canExecute;
  public Command(Action action) : this(action, null) { }
  public Command(Action action, Func<bool> canExecute) { this.action = action; this.canExecute = canExecute; }
  public bool CanExecute(object parameter) { return canExecute == null || canExecute(); }
  public void Execute(object parameter) { if (action != null) action(); }
  public event EventHandler CanExecuteChanged;
  public void Refresh() { var h = CanExecuteChanged; if (h != null) h(this, EventArgs.Empty); }
 }
}